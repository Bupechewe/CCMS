import { describe, expect, it } from 'vitest'

// Guards the Phase 2 design rules: no purple, no coloured left-edge strips, no browser pop-ups.
const raw = {
  ...import.meta.glob('../**/*.{ts,tsx,css,svg}', { query: '?raw', import: 'default', eager: true }),
  ...import.meta.glob('../../public/*', { query: '?raw', import: 'default', eager: true }),
  ...import.meta.glob('../../index.html', { query: '?raw', import: 'default', eager: true }),
} as Record<string, string>
const sources = Object.entries(raw)
  .filter(([file]) => !file.endsWith('design-rules.test.ts'))
  .map(([file, text]) => ({ file, text }))

function hue(hex: string): { hue: number; saturation: number } {
  const full = hex.length === 3 ? hex.split('').map((c) => c + c).join('') : hex
  const [r, g, b] = [0, 2, 4].map((i) => parseInt(full.slice(i, i + 2), 16) / 255)
  const max = Math.max(r, g, b), min = Math.min(r, g, b), d = max - min
  if (d === 0) return { hue: 0, saturation: 0 }
  let h = max === r ? ((g - b) / d) % 6 : max === g ? (b - r) / d + 2 : (r - g) / d + 4
  h = (h * 60 + 360) % 360
  const l = (max + min) / 2
  return { hue: h, saturation: d / (1 - Math.abs(2 * l - 1)) }
}

describe('design rules', () => {
  it('scans the source files', () => {
    expect(sources.length).toBeGreaterThan(50)
  })

  it('has no purple colour names', () => {
    const hits = sources.filter(({ text }) => /\b[a-z:-]*(indigo|violet|purple|fuchsia)[a-z0-9/-]*/i.test(text)).map((s) => s.file)
    expect(hits).toEqual([])
  })

  it('has no purple hex colours', () => {
    const hits: string[] = []
    for (const { file, text } of sources) {
      for (const match of text.matchAll(/#([0-9a-f]{6}|[0-9a-f]{3})\b/gi)) {
        const { hue: h, saturation } = hue(match[1])
        if (h >= 255 && h <= 320 && saturation > 0.15) hits.push(`${file} ${match[0]}`)
      }
    }
    expect(hits).toEqual([])
  })

  it('has no coloured left-edge strips', () => {
    const hits: string[] = []
    for (const { file, text } of sources) {
      for (const match of text.matchAll(/border-(?:l|s)-(?:[2-9]|\[)[^\s"'`]*|border-(?:left|inline-start)\s*:\s*[2-9]px[^;}]*/g)) hits.push(`${file} ${match[0]}`)
    }
    expect(hits).toEqual([])
  })

  it('does not use browser pop-ups', () => {
    const hits = sources.filter(({ text }) => /window\.(confirm|alert|prompt)\(|(?<![.\w])alert\(/.test(text)).map((s) => s.file)
    expect(hits).toEqual([])
  })
})
