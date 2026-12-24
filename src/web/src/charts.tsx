import { useRef, useState, type PointerEvent, type ReactNode } from 'react'

const width = 360
const height = 150
const left = 30
const bottom = 20
const top = 8

/** The smallest round axis that holds `max`, with up to 4 steps. */
export function niceAxis(max: number) {
  const rough = Math.max(max, 1e-9) / 4
  const power = 10 ** Math.floor(Math.log10(rough))
  const step = [1, 2, 5, 10].find((m) => m * power >= rough * 0.999)! * power
  return Array.from({ length: Math.ceil(max / step - 1e-6) + 1 || 2 }, (_, i) => Number((i * step).toPrecision(6)))
}

interface Frame {
  label: string
  /** One per slot along the bottom; blank ones are skipped. */
  ticks: string[]
  max: number
  slots: number
  tip: (slot: number) => ReactNode
  children: (at: { x: (slot: number) => number; y: (value: number) => number; hover: number | null; band: number }) => ReactNode
  table: { head: string[]; rows: (string | number)[][] }
}

/** Axes, a tooltip that follows the pointer or finger, and the same numbers as a table. */
export function Chart({ label, ticks, max, slots, tip, children, table }: Frame) {
  const svg = useRef<SVGSVGElement>(null)
  const [hover, setHover] = useState<number | null>(null)
  const axis = niceAxis(max)
  const band = (width - left) / slots
  const x = (slot: number) => left + band * (slot + 0.5)
  const y = (value: number) => height - bottom - (value / axis.at(-1)!) * (height - bottom - top)
  const track = (e: PointerEvent) => {
    const box = svg.current!.getBoundingClientRect()
    const slot = Math.floor((((e.clientX - box.left) / box.width) * width - left) / band)
    setHover(slot >= 0 && slot < slots ? slot : null)
  }
  return (
    <div>
      <div className="relative">
        <svg ref={svg} viewBox={`0 0 ${width} ${height}`} role="img" aria-label={label} className="w-full touch-pan-y select-none" onPointerMove={track} onPointerDown={track} onPointerLeave={() => setHover(null)}>
          {axis.map((value) => (
            <g key={value}>
              <line x1={left} x2={width} y1={y(value)} y2={y(value)} className="stroke-line" />
              <text x={left - 6} y={y(value) + 3.5} textAnchor="end" className="fill-soft text-[10px] tabular-nums">{value >= 1000 ? `${value / 1000}k` : value}</text>
            </g>
          ))}
          {children({ x, y, hover, band })}
          {ticks.map((tick, i) => tick && <text key={i} x={x(i) > width - 18 ? width : x(i)} y={height - 5} textAnchor={x(i) > width - 18 ? 'end' : 'middle'} className="fill-soft text-[10px]">{tick}</text>)}
        </svg>
        {hover !== null && (
          <div role="status" className="pointer-events-none absolute top-0 z-10 max-w-48 rounded-lg border border-line bg-card px-3 py-2 text-sm shadow-lg"
            style={hover < slots / 2 ? { left: `${(x(hover) / width) * 100 + 3}%` } : { right: `${100 - (x(hover) / width) * 100 + 3}%` }}>
            {tip(hover)}
          </div>
        )}
      </div>
      <details className="mt-1 text-sm">
        <summary className="cursor-pointer text-soft">Show as a table</summary>
        <div className="mt-2 max-h-64 overflow-auto">
          <table className="w-full text-left tabular-nums">
            <thead><tr>{table.head.map((h) => <th key={h} className="py-1 pr-3 font-medium">{h}</th>)}</tr></thead>
            <tbody>{table.rows.map((row, i) => <tr key={i} className="border-t border-line">{row.map((cell, j) => <td key={j} className="py-1 pr-3">{cell}</td>)}</tr>)}</tbody>
          </table>
        </div>
      </details>
    </div>
  )
}

export function Bar({ x, y, base, width: w, dim }: { x: number; y: number; base: number; width: number; dim?: boolean }) {
  const h = base - y
  if (h <= 0) return null
  const r = Math.min(4, h, w / 2)
  return <path className={`fill-series1 ${dim ? 'opacity-50' : ''}`} d={`M${x - w / 2} ${base}v${r - h}q0 ${-r} ${r} ${-r}h${w - 2 * r}q${r} 0 ${r} ${r}v${h - r}z`} />
}

export const Legend = ({ items }: { items: { label: string; color: string }[] }) => (
  <ul className="mb-2 flex flex-wrap gap-4 text-sm text-soft">
    {items.map((i) => <li key={i.label} className="flex items-center gap-2"><span className={`h-0.5 w-4 rounded ${i.color}`} />{i.label}</li>)}
  </ul>
)
