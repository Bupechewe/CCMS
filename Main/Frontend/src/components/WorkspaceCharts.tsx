import { useEffect, useRef } from 'react'
import { EmptyState } from './ui/EmptyState'
import { timeZoneLabel } from '../config/timeZone'
import { Link } from 'react-router'

function shortUtcDate(value: string) {
  return new Intl.DateTimeFormat(undefined, { month: 'short', day: 'numeric', timeZone: 'UTC' })
    .format(new Date(value + 'T00:00:00Z'))
}

export function SubmissionTrend({ days }: { days: Array<{ date: string; count: number }> }) {
  const ref = useRef<HTMLCanvasElement>(null)
  const max = Math.max(4, Math.ceil(Math.max(0, ...days.map((day) => day.count)) / 4) * 4)
  useEffect(() => {
    const canvas = ref.current
    const ctx = canvas?.getContext('2d')
    if (!canvas || !ctx || days.length === 0) return

    const { width, height } = canvas
    const pad = 6
    const plotHeight = height - 2 * pad
    ctx.clearRect(0, 0, width, height)
    ctx.strokeStyle = '#e2e8f0'
    ctx.lineWidth = 1

    for (let step = 0; step <= 4; step++) {
      ctx.beginPath()
      const y = pad + step * plotHeight / 4
      ctx.moveTo(pad, y)
      ctx.lineTo(width - pad, y)
      ctx.stroke()
    }

    const colour = getComputedStyle(canvas).color
    ctx.strokeStyle = colour
    ctx.fillStyle = colour
    ctx.lineWidth = 3
    ctx.lineJoin = 'round'
    ctx.lineCap = 'round'
    ctx.beginPath()
    const points = days.map((day, index) => [
      days.length === 1 ? width / 2 : pad + index * (width - 2 * pad) / (days.length - 1),
      height - pad - day.count / max * plotHeight,
    ])
    points.forEach(([x, y], index) => {
      if (index === 0) ctx.moveTo(x, y)
      else ctx.lineTo(x, y)
    })
    ctx.stroke()
    if (points.length === 1) {
      ctx.beginPath()
      ctx.arc(points[0][0], points[0][1], 4, 0, Math.PI * 2)
      ctx.fill()
    }
  }, [days, max])

  if (days.length === 0 || days.every((day) => day.count === 0)) {
    return <EmptyState title="No complaints were submitted in this period" />
  }

  return (
    <figure>
      <div className="workspace-chart" aria-hidden="true">
        <div className="workspace-chart-scale">{[max, max * .75, max * .5, max * .25, 0].map((value) => <span key={value}>{value}</span>)}</div>
        <div>
          <canvas ref={ref} width={720} height={180} />
          <div className="workspace-chart-dates">
            <span>{shortUtcDate(days[0].date)}</span>
            {days.length > 1 && <span>{shortUtcDate(days[days.length - 1].date)}</span>}
          </div>
        </div>
      </div>
      <figcaption className="workspace-meta">Complaints submitted per day ({timeZoneLabel()})</figcaption>
      <details className="workspace-chart-details">
        <summary>View daily counts</summary>
        <table>
          <thead><tr><th scope="col">Date ({timeZoneLabel()})</th><th scope="col">Complaints</th></tr></thead>
          <tbody>{days.map((day) => <tr key={day.date}><td>{day.date}</td><td>{day.count.toLocaleString()}</td></tr>)}</tbody>
        </table>
      </details>
    </figure>
  )
}

export function Distribution({ items }: {
  items: Array<{ id: string; label: string; count: number; to: string }>
}) {
  if (items.length === 0) return <EmptyState title="No complaints match this view" />
  const highest = Math.max(1, ...items.map((item) => item.count))
  return (
    <ul className="workspace-distribution">
      {items.map(({ id, label, count, to }) => (
        <li key={id}>
          <div>
            <Link className="min-w-0 break-words" to={to}>{label}</Link>
            <strong>{count.toLocaleString()}</strong>
          </div>
          <div className="workspace-bar" aria-hidden="true"><span style={{ width: `${count / highest * 100}%` }} /></div>
        </li>
      ))}
    </ul>
  )
}
