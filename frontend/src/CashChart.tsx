import { useId } from 'react'
import type { DailyCash } from './api'
import { cashScale, chartSummary } from './cashDays'
import { compactRupiah, rupiah, shortDate } from './format'

interface Props {
  days: DailyCash[]
  /** Kas tanpa tindakan, digambar sebagai garis putus-putus. */
  baseline: DailyCash[] | null
  /** Kas yang sudah tercatat. Sisa kas hari pertama masih perkiraan, misalnya tagihan yang baru akan ditagih. */
  realCash: number
  targetDate: string
  minimumCash: number
  active: string
  onHover?: (date: string | null) => void
  onSelect?: (date: string) => void
}

/** Garis bertingkat: kas satu hari tetap sampai ada uang masuk atau keluar. Arsiran berarti perkiraan. Setiap nilainya juga bisa dibaca lewat kalender dan tombol hari di sebelahnya. */
export function CashChart({ days, baseline, realCash, targetDate, minimumCash, active, onHover, onSelect }: Props) {
  const { ticks, percent } = cashScale([...days, ...(baseline ?? [])].map((d) => d.cash).concat(minimumCash))
  const activeIndex = days.findIndex((d) => d.date === active)
  const current = days[activeIndex]
  const targetIndex = days.findIndex((d) => d.date === targetDate)
  const labelEvery = days.length > 20 ? 5 : 3
  const lineId = useId()
  // Sedikit di bawah batas, supaya kas yang tepat di batas minimum masih berwarna cukup.
  const limit = 101 - percent(minimumCash)
  const line = (values: DailyCash[]) => values.map((d, i) => `${i === 0 ? 'M0 ' : 'V'}${100 - percent(d.cash)}H${i + 1}`).join('')
  const activeLeft = `${((activeIndex + 0.5) / days.length) * 100}%`

  return (
    <div className="chart" role="img" aria-label={chartSummary(days, targetDate, rupiah)}>
      <div className="plot" onPointerLeave={() => onHover?.(null)}>
        {ticks.map((tick) => (
          <div key={tick} className={tick === 0 ? 'tick tick-zero' : 'tick'} style={{ bottom: `${percent(tick)}%` }}>
            <span>{compactRupiah(tick)}</span>
          </div>
        ))}
        {minimumCash > 0 && (
          <div className="minimum" style={{ bottom: `${percent(minimumCash)}%` }}>
            <span>Batas minimum {compactRupiah(minimumCash)}</span>
          </div>
        )}
        <div className="bars">
          {days.map((day, index) => {
            const isLabelled = Math.abs(index - Math.max(targetIndex, 0)) % labelEvery === 0
            const from = percent(Math.min(0, day.cash))
            return (
              <div
                key={day.date}
                className={day.date === active ? 'slot is-active' : 'slot'}
                onPointerEnter={(event) => event.pointerType === 'mouse' && onHover?.(day.date)}
                onClick={() => onSelect?.(day.date)}
              >
                <i
                  className={day.cash < minimumCash ? 'bar bar-below' : 'bar'}
                  style={{ bottom: `${from}%`, height: `${percent(Math.max(0, day.cash)) - from}%` }}
                >
                  {index === 0 && day.cash > 0 && realCash > 0 && (
                    <i className="real" style={{ height: `${Math.min(1, realCash / day.cash) * 100}%` }} />
                  )}
                </i>
                {isLabelled && <span className={day.date === targetDate ? 'date is-target' : 'date'}>{shortDate(day.date)}</span>}
              </div>
            )
          })}
        </div>
        <svg key={days.length} className="lines" viewBox={`0 0 ${days.length} 100`} preserveAspectRatio="none" aria-hidden="true">
          <linearGradient id={lineId} gradientUnits="userSpaceOnUse" x1="0" x2="0" y1="0" y2="100">
            <stop offset={`${limit}%`} className="stop-enough" />
            <stop offset={`${limit}%`} className="stop-short" />
          </linearGradient>
          {baseline && <path className="before" d={line(baseline)} />}
          <path className="line" d={line(days)} stroke={`url(#${lineId})`} />
        </svg>
        {current && (
          <>
            <i className="guide" style={{ left: activeLeft }} />
            <i
              className={current.cash < minimumCash ? 'point is-below' : 'point'}
              style={{ left: activeLeft, bottom: `${percent(current.cash)}%` }}
            />
            <p
              className={`bubble ${active === targetDate ? (current.cash >= minimumCash ? 'bubble-enough' : 'bubble-short') : ''}`}
              // Balon ikut bergeser ke dalam di dekat tepi, supaya tidak terpotong.
              style={{ left: activeLeft, translate: `${-((activeIndex + 0.5) / days.length) * 100}% 0` }}
            >
              {active === targetDate && 'Target '}
              {shortDate(active)}: <b>{compactRupiah(current.cash)}</b>
            </p>
          </>
        )}
      </div>
    </div>
  )
}
