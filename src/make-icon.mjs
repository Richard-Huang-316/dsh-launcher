// Build DeepSeekHarness.ico from the official DeepSeek Harness favicon SVG.
// Usage: node make-icon.mjs <input.svg> <output.ico>
// Renders 16/24/32/48/64/128/256 px PNGs with the globally installed sharp
// package and assembles them into one PNG-compressed ICO container (no other
// dependencies, no network access).
import { createRequire } from 'node:module'
import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs'
import { dirname, join } from 'node:path'

const svgPath = process.argv[2]
const outPath = process.argv[3]
if (!svgPath || !outPath) {
  console.error('usage: node make-icon.mjs <input.svg> <output.ico>')
  process.exit(2)
}
if (!existsSync(svgPath)) {
  console.error(`input svg not found: ${svgPath}`)
  process.exit(2)
}

const globalNpmRoot = join(process.env.APPDATA || '', 'npm', 'node_modules')
const sharpPackageJson = join(globalNpmRoot, 'sharp', 'package.json')
if (!existsSync(sharpPackageJson)) {
  console.error(`sharp not found under ${globalNpmRoot}; install it with: npm install -g sharp`)
  process.exit(2)
}

const requireFromGlobal = createRequire(sharpPackageJson)
const sharp = requireFromGlobal('sharp')

const svg = readFileSync(svgPath)
const sizes = [16, 24, 32, 48, 64, 128, 256]

const pngs = await Promise.all(
  sizes.map(async (size) => {
    const png = await sharp(svg, { density: 72 })
      .resize(size, size, { fit: 'contain' })
      .png()
      .toBuffer()
    return { size, png }
  }),
)

const entrySize = 16
const offset0 = 6 + entrySize * pngs.length
const ico = Buffer.alloc(offset0)
ico.writeUInt16LE(0, 0) // reserved
ico.writeUInt16LE(1, 2) // type: icon
ico.writeUInt16LE(pngs.length, 4) // image count

let offset = offset0
pngs.forEach(({ size, png }, index) => {
  const at = 6 + index * entrySize
  ico.writeUInt8(size === 256 ? 0 : size, at + 0) // width
  ico.writeUInt8(size === 256 ? 0 : size, at + 1) // height
  ico.writeUInt8(0, at + 2) // palette
  ico.writeUInt8(0, at + 3) // reserved
  ico.writeUInt16LE(1, at + 4) // color planes
  ico.writeUInt16LE(32, at + 6) // bits per pixel
  ico.writeUInt32LE(png.length, at + 8) // payload size
  ico.writeUInt32LE(offset, at + 12) // payload offset
  offset += png.length
})

mkdirSync(dirname(outPath), { recursive: true })
const parts = [ico]
for (const { png } of pngs) parts.push(png)
writeFileSync(outPath, Buffer.concat(parts))
console.log(`wrote ${outPath} (${sizes.length} sizes: ${sizes.join(', ')})`)
