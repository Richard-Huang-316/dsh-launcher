using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: AssemblyTitle("DeepSeek Harness Launcher")]
[assembly: AssemblyProduct("DeepSeek Harness")]
[assembly: AssemblyDescription("Starts the DeepSeek Harness web UI in the background, opens it in the default browser, and optionally stops the service after the page has been closed for a while.")]
[assembly: AssemblyCompany("DeepSeek AI")]
[assembly: AssemblyCopyright("MIT License")]
[assembly: AssemblyVersion("0.3.0.0")]
[assembly: AssemblyFileVersion("0.3.0.0")]

namespace DeepSeekHarness.Launcher
{
    /// <summary>
    /// Double-click launcher for the local DeepSeek Harness web UI.
    ///
    /// Behavior: if http://127.0.0.1:3080 already listens, just open the
    /// browser. Otherwise start `node <dsh>/lib/bin.js web` hidden, poll the
    /// port (0.5s interval, 120s budget), then open the browser.
    ///
    /// Watchdog (enabled by default): after the page opens, the launcher stays
    /// resident and monitors the port. When no ESTABLISHED connection has been
    /// seen for DSH_LAUNCHER_IDLE_STOP_MS (default 10 minutes), it asks
    /// /api/session.list whether any session is still running:
    ///   - running sessions exist: postpone the stop and reopen the page;
    ///   - nothing running: end the service process tree and exit;
    ///   - the service disappears on its own: exit quietly.
    /// A per-user named mutex guarantees at most one watchdog.
    ///
    /// Optional environment overrides (used by the test suite):
    ///   DSH_HOME                    dsh home (default %USERPROFILE%\.dsh)
    ///   DSH_LAUNCHER_NODE           node.exe path
    ///   DSH_LAUNCHER_BIN            dsh lib/bin.js path
    ///   DSH_LAUNCHER_WORKDIR        working directory for the server
    ///   DSH_LAUNCHER_URL            web URL (default http://127.0.0.1:3080)
    ///   DSH_LAUNCHER_PORT           port override (wins over URL)
    ///   DSH_LAUNCHER_TIMEOUT_MS     startup wait budget (default 120000)
    ///   DSH_LAUNCHER_EXTRA_ARGS     extra args appended after `web`
    ///   DSH_LAUNCHER_AUTO_STOP      0 disables the watchdog entirely
    ///   DSH_LAUNCHER_IDLE_STOP_MS   page-closed grace period (default 600000)
    ///   DSH_LAUNCHER_POLL_MS        watchdog poll interval (default 15000)
    ///   DSH_LAUNCHER_NO_OPEN        set to skip opening the browser
    ///   DSH_LAUNCHER_NO_DIALOG      set to log failures instead of MessageBox
    ///   DSH_LAUNCHER_LOG            log file override
    /// </summary>
    internal static class Program
    {
        private const string DefaultUrl = "http://127.0.0.1:3080";
        private const int DefaultPort = 3080;
        private const int DefaultTimeoutMs = 120000;
        private const int DefaultIdleStopMs = 600000;
        private const int DefaultPollMs = 15000;
        private const int ProbeIntervalMs = 500;
        private const int ConnectProbeMs = 800;
        private const int ApiTimeoutMs = 5000;
        private const int MaxApiErrors = 4;
        private const string StartMutexName = "Local\\DeepSeekHarnessLauncher-";
        private const string WatchdogMutexName = "Local\\DeepSeekHarnessWatchdog-";

        [STAThread]
        private static int Main()
        {
            string home = ReadEnv("DSH_HOME");
            if (home.Length == 0)
            {
                home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dsh");
            }

            string nodePath = ReadEnv("DSH_LAUNCHER_NODE");
            if (nodePath.Length == 0) nodePath = FindNodePath();
            string binPath = ReadEnv("DSH_LAUNCHER_BIN", Path.Combine(home, "profiles", "node_modules", "@deepseek-ai", "dsh", "lib", "bin.js"));
            string workDir = ReadEnv("DSH_LAUNCHER_WORKDIR");
            string url;
            int port;
            ResolveTarget(out url, out port);
            int timeoutMs = ReadInt("DSH_LAUNCHER_TIMEOUT_MS", DefaultTimeoutMs);
            bool autoStop = ReadEnv("DSH_LAUNCHER_AUTO_STOP").Trim() != "0";
            int idleStopMs = ReadInt("DSH_LAUNCHER_IDLE_STOP_MS", DefaultIdleStopMs);
            int pollMs = ClampPoll(ReadInt("DSH_LAUNCHER_POLL_MS", DefaultPollMs));
            bool noOpen = ReadEnv("DSH_LAUNCHER_NO_OPEN").Length > 0;
            bool noDialog = ReadEnv("DSH_LAUNCHER_NO_DIALOG").Length > 0;
            string extraArgs = ReadEnv("DSH_LAUNCHER_EXTRA_ARGS").Trim();
            string logPath = ReadEnv("DSH_LAUNCHER_LOG", Path.Combine(home, "dsh-launcher", "launcher.log"));

            Log(logPath, "start url=" + url + " port=" + port.ToString()
                + " timeout=" + timeoutMs.ToString() + "ms"
                + " autoStop=" + (autoStop ? "on" : "off")
                + " idleStop=" + idleStopMs.ToString() + "ms"
                + " poll=" + pollMs.ToString() + "ms");

            int readyCode = EnsureReady(nodePath, binPath, workDir, home, extraArgs, port, timeoutMs, noDialog, logPath);
            if (readyCode != 0) return readyCode;

            if (!noOpen) OpenBrowser(url, logPath);

            if (!autoStop)
            {
                Log(logPath, "auto-stop disabled; launcher exits after opening the page");
                return 0;
            }

            bool ownsWatchdog;
            using (Mutex watchdog = new Mutex(true, WatchdogMutexName + Environment.UserName, out ownsWatchdog))
            {
                if (!ownsWatchdog)
                {
                    Log(logPath, "another watchdog instance is already monitoring the service");
                    return 0;
                }
                return MonitorLoop(url, port, idleStopMs, pollMs, noOpen, logPath);
            }
        }

        /// <summary>
        /// Make the service ready. Returns 0 when the port listens, 1 when the
        /// start budget elapsed, or 2 when a prerequisite is missing.
        /// </summary>
        private static int EnsureReady(
            string nodePath,
            string binPath,
            string workDir,
            string home,
            string extraArgs,
            int port,
            int timeoutMs,
            bool noDialog,
            string logPath)
        {
            if (IsPortOpen(port, ConnectProbeMs))
            {
                Log(logPath, "service already running on port " + port.ToString());
                return 0;
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, StartMutexName + Environment.UserName, out createdNew))
            {
                if (!createdNew)
                {
                    Log(logPath, "another launcher is starting the service; waiting for port " + port.ToString());
                    bool ready = WaitForPort(port, timeoutMs);
                    Log(logPath, ready ? "service ready via other launcher" : "timed out waiting for other launcher");
                    if (!ready && !noDialog)
                    {
                        ShowError("DeepSeek Harness 启动超时。\n\n另一个启动器正在启动服务，但在限定时间内未就绪。\n\n日志文件：\n" + logPath);
                    }
                    return ready ? 0 : 1;
                }

                try
                {
                    if (!File.Exists(nodePath))
                    {
                        Log(logPath, "node.exe not found: " + nodePath);
                        if (!noDialog)
                        {
                            ShowError("未找到 Node.js：\n" + nodePath + "\n\n请安装 Node.js 后重试。\n\n日志文件：\n" + logPath);
                        }
                        return 2;
                    }
                    if (!File.Exists(binPath))
                    {
                        Log(logPath, "dsh entry not found: " + binPath);
                        if (!noDialog)
                        {
                            ShowError("未找到 DeepSeek Harness 入口：\n" + binPath + "\n\n请确认 DeepSeek Harness 已安装。\n\n日志文件：\n" + logPath);
                        }
                        return 2;
                    }
                    if (!Directory.Exists(workDir))
                    {
                        Log(logPath, "work dir missing, using dsh home instead: " + workDir);
                        workDir = home;
                    }

                    string commandLine = Quote(nodePath) + " " + Quote(binPath) + " web";
                    if (extraArgs.Length > 0) commandLine += " " + extraArgs;
                    Log(logPath, "starting dsh: " + commandLine);

                    Process server = StartServer(nodePath, binPath, workDir, home, extraArgs);
                    Log(logPath, "dsh process started pid=" + server.Id.ToString());

                    bool ready = WaitForPort(port, timeoutMs);
                    if (ready)
                    {
                        Log(logPath, "service ready");
                        return 0;
                    }

                    Log(logPath, "start timed out after " + timeoutMs.ToString() + "ms; the service may still be starting");
                    if (!noDialog)
                    {
                        ShowError("DeepSeek Harness 启动超时。\n\n服务可能仍在后台启动，请稍后手动刷新浏览器：\n端口 " + port.ToString() + "\n\n日志文件：\n" + logPath);
                    }
                    return 1;
                }
                finally
                {
                    mutex.ReleaseMutex();
                }
            }
        }

        /// <summary>
        /// Idle watchdog loop. Returns after the service was stopped or left.
        /// </summary>
        private static int MonitorLoop(string url, int port, int idleStopMs, int pollMs, bool noOpen, string logPath)
        {
            Log(logPath, "watchdog active: grace=" + idleStopMs.ToString() + "ms poll=" + pollMs.ToString() + "ms");
            DateTime idleSince = DateTime.MinValue;
            int apiErrors = 0;

            while (true)
            {
                Thread.Sleep(pollMs);

                int listenerPid = FindListenerPid(port);
                if (listenerPid <= 0)
                {
                    Log(logPath, "service is no longer listening; watchdog exits");
                    return 0;
                }

                if (HasEstablished(port))
                {
                    if (idleSince != DateTime.MinValue) Log(logPath, "page connection seen; idle timer reset");
                    idleSince = DateTime.MinValue;
                    apiErrors = 0;
                    continue;
                }

                if (idleSince == DateTime.MinValue)
                {
                    idleSince = DateTime.UtcNow;
                    Log(logPath, "no page connections; idle grace started (" + idleStopMs.ToString() + "ms)");
                    continue;
                }

                if ((DateTime.UtcNow - idleSince).TotalMilliseconds < idleStopMs) continue;

                bool? running = AnyRunningSession(url, logPath);
                if (running == null)
                {
                    apiErrors += 1;
                    Log(logPath, "activity check failed (" + apiErrors.ToString() + " consecutive); postponing stop");
                    idleSince = DateTime.UtcNow;
                    if (apiErrors >= MaxApiErrors)
                    {
                        Log(logPath, "activity check keeps failing; watchdog exits and leaves the service running");
                        return 0;
                    }
                    continue;
                }
                apiErrors = 0;

                if (running.Value)
                {
                    Log(logPath, "running sessions detected; postponing stop and reopening the page");
                    if (!noOpen) OpenBrowser(url, logPath);
                    idleSince = DateTime.MinValue;
                    continue;
                }

                Log(logPath, "idle grace elapsed with no running sessions; stopping service pid=" + listenerPid.ToString());
                StopProcessTree(listenerPid, logPath);
                return 0;
            }
        }

        private static void ResolveTarget(out string url, out int port)
        {
            string rawPort = ReadEnv("DSH_LAUNCHER_PORT");
            string rawUrl = ReadEnv("DSH_LAUNCHER_URL");
            if (rawPort.Length > 0)
            {
                port = ParsePort(rawPort, DefaultPort);
                url = "http://127.0.0.1:" + port.ToString();
                return;
            }
            url = rawUrl.Length > 0 ? rawUrl : DefaultUrl;
            port = PortFromUrl(url);
        }

        private static Process StartServer(string nodePath, string binPath, string workDir, string home, string extraArgs)
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = nodePath;
            psi.Arguments = Quote(binPath) + " web" + (extraArgs.Length > 0 ? " " + extraArgs : "");
            psi.WorkingDirectory = workDir;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.EnvironmentVariables["DSH_HOME"] = home;
            return Process.Start(psi);
        }

        private static bool WaitForPort(int port, int timeoutMs)
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < deadline)
            {
                if (IsPortOpen(port, ConnectProbeMs)) return true;
                Thread.Sleep(ProbeIntervalMs);
            }
            return IsPortOpen(port, ConnectProbeMs);
        }

        private static bool IsPortOpen(int port, int timeoutMs)
        {
            TcpClient client = new TcpClient();
            try
            {
                IAsyncResult result = client.BeginConnect(IPAddress.Loopback, port, null, null);
                bool completed = result.AsyncWaitHandle.WaitOne(timeoutMs, false);
                if (!completed)
                {
                    client.Close();
                    return false;
                }
                client.EndConnect(result);
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                client.Close();
            }
        }

        /// <summary>Parse `netstat -ano -p tcp` and return the PID listening on the port, or 0.</summary>
        private static int FindListenerPid(int port)
        {
            foreach (string[] fields in NetstatRows())
            {
                if (fields.Length < 5 || fields[3] != "LISTENING") continue;
                if (PortOf(fields[1]) != port) continue;
                int pid;
                if (int.TryParse(fields[4], out pid) && pid > 0) return pid;
            }
            return 0;
        }

        /// <summary>Whether at least one ESTABLISHED connection exists on the port.</summary>
        private static bool HasEstablished(int port)
        {
            foreach (string[] fields in NetstatRows())
            {
                if (fields.Length < 5 || fields[3] != "ESTABLISHED") continue;
                if (PortOf(fields[1]) == port) return true;
            }
            return false;
        }

        private static List<string[]> NetstatRows()
        {
            List<string[]> rows = new List<string[]>();
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = "netstat.exe";
            psi.Arguments = "-ano -p tcp";
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            try
            {
                using (Process process = Process.Start(psi))
                {
                    string output = process.StandardOutput.ReadToEnd();
                    process.WaitForExit(10000);
                    string[] lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    foreach (string line in lines)
                    {
                        string[] fields = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        if (fields.Length >= 5) rows.Add(fields);
                    }
                }
            }
            catch
            {
                // A failed probe must read as "no information" so the watchdog
                // waits for the next poll instead of stopping blindly.
            }
            return rows;
        }

        private static int PortOf(string address)
        {
            int at = address.LastIndexOf(':');
            if (at < 0) return -1;
            int port;
            return int.TryParse(address.Substring(at + 1), out port) ? port : -1;
        }

        /// <summary>POST /api/session.list and report whether any session is running; null on error.</summary>
        private static bool? AnyRunningSession(string url, string logPath)
        {
            try
            {
                string endpoint = url.TrimEnd('/') + "/api/session.list";
                string body = "{\"type\":\"client-request\",\"rpcId\":\"dsh-launcher\",\"method\":\"session.list\",\"payload\":{}}";
                byte[] bytes = Encoding.UTF8.GetBytes(body);

                HttpWebRequest request = (HttpWebRequest)WebRequest.Create(endpoint);
                request.Method = "POST";
                request.ContentType = "application/json";
                request.Timeout = ApiTimeoutMs;
                request.ReadWriteTimeout = ApiTimeoutMs;
                request.UserAgent = "DeepSeekHarnessLauncher/0.2";
                using (Stream stream = request.GetRequestStream())
                {
                    stream.Write(bytes, 0, bytes.Length);
                }

                string text;
                using (WebResponse response = request.GetResponse())
                using (StreamReader reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                {
                    text = reader.ReadToEnd();
                }

                JavaScriptSerializer serializer = new JavaScriptSerializer();
                Dictionary<string, object> root = serializer.DeserializeObject(text) as Dictionary<string, object>;
                Dictionary<string, object> result = GetDict(root, "result");
                if (result == null)
                {
                    Log(logPath, "activity check: unexpected response envelope");
                    return null;
                }
                object okValue = GetValue(result, "ok");
                if (!(okValue is bool) || !(bool)okValue)
                {
                    Log(logPath, "activity check: server rejected session.list");
                    return null;
                }
                Dictionary<string, object> value = GetDict(result, "value");
                object[] items = GetValue(value, "items") as object[];
                int running = 0;
                if (items != null)
                {
                    foreach (object item in items)
                    {
                        Dictionary<string, object> row = item as Dictionary<string, object>;
                        object runningValue = GetValue(row, "running");
                        if (runningValue is bool && (bool)runningValue) running += 1;
                    }
                }
                Log(logPath, "activity check: " + running.ToString() + " running session(s)");
                return running > 0;
            }
            catch (Exception ex)
            {
                Log(logPath, "activity check request failed: " + ex.Message);
                return null;
            }
        }

        private static Dictionary<string, object> GetDict(Dictionary<string, object> parent, string key)
        {
            return GetValue(parent, key) as Dictionary<string, object>;
        }

        private static object GetValue(Dictionary<string, object> parent, string key)
        {
            if (parent == null) return null;
            object value;
            return parent.TryGetValue(key, out value) ? value : null;
        }

        /// <summary>End the service process tree with taskkill; best effort, logged.</summary>
        private static void StopProcessTree(int pid, string logPath)
        {
            try
            {
                if (!IsNodeProcess(pid))
                {
                    Log(logPath, "listener pid=" + pid.ToString() + " is not node.exe; refusing to kill it");
                    return;
                }
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "taskkill.exe";
                psi.Arguments = "/PID " + pid.ToString() + " /T /F";
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                using (Process process = Process.Start(psi))
                {
                    string output = process.StandardOutput.ReadToEnd();
                    process.WaitForExit(10000);
                    Log(logPath, "taskkill finished with exit code " + process.ExitCode.ToString() + ": " + output.Trim());
                }
            }
            catch (Exception ex)
            {
                Log(logPath, "failed to stop service: " + ex.Message);
            }
        }

        private static bool IsNodeProcess(int pid)
        {
            try
            {
                using (Process process = Process.GetProcessById(pid))
                {
                    return string.Equals(process.ProcessName, "node", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch
            {
                return false;
            }
        }

        private static void OpenBrowser(string url, string logPath)
        {
            try
            {
                Process.Start(url);
                Log(logPath, "opened default browser with " + url);
            }
            catch (Exception ex)
            {
                Log(logPath, "failed to open browser: " + ex.Message);
            }
        }

        private static void ShowError(string text)
        {
            MessageBox.Show(text, "DeepSeek Harness Launcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        private static void Log(string logPath, string message)
        {
            try
            {
                string dir = Path.GetDirectoryName(logPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.AppendAllText(logPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + message + Environment.NewLine, Encoding.UTF8);
            }
            catch
            {
                // Logging is best effort; the launcher must not fail because a
                // log path is unwritable.
            }
        }

        private static string FindNodePath()
        {
            string[] fixedCandidates = {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nodejs", "node.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "nodejs", "node.exe"),
            };
            foreach (string candidate in fixedCandidates)
            {
                if (File.Exists(candidate)) return candidate;
            }
            string pathEnv = Environment.GetEnvironmentVariable("Path") ?? "";
            foreach (string dir in pathEnv.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string candidate = Path.Combine(dir.Trim(), "node.exe");
                if (File.Exists(candidate)) return candidate;
            }
            return "node.exe";
        }
        private static string ReadEnv(string name)
        {
            string value = Environment.GetEnvironmentVariable(name);
            return value == null ? "" : value;
        }

        private static string ReadEnv(string name, string fallback)
        {
            string value = ReadEnv(name);
            return value.Length == 0 ? fallback : value;
        }

        private static int ReadInt(string name, int fallback)
        {
            int value;
            return int.TryParse(ReadEnv(name), out value) && value > 0 ? value : fallback;
        }

        private static int ClampPoll(int value)
        {
            return value < 500 ? 500 : value;
        }

        private static int ParsePort(string raw, int fallback)
        {
            int value;
            return int.TryParse(raw, out value) && value > 0 && value <= 65535 ? value : fallback;
        }

        private static int PortFromUrl(string url)
        {
            try
            {
                return new Uri(url).Port;
            }
            catch
            {
                return DefaultPort;
            }
        }

        private static string Quote(string value)
        {
            return "\"" + value + "\"";
        }
    }
}
