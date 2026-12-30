import type { DailyCash } from './api'
import { cashScale, chartSummary } from './cashDays'
import { compactRupiah, rupiah, shortDate } from './format'

interface Props {
  days: DailyCash[]
  /** Kas tanpa tindakan, digambar sebagai garis pendek di atas batang rencana. */
  baseline: DailyCash[] | null
  /** Kas yang sudah tercatat. Sisa batang hari pertama masih perkiraan, misalnya tagihan yang baru akan ditagih. */
  realCash: number
  targetDate: string
  minimumCash: number
  active: string
  onHover?: (date: string | null) => void
  onSelect?: (date: string) => void
}

/** Batang per hari. Setiap nilainya juga bisa dibaca lewat kalender dan tombol hari di sebelahnya. */
export function CashChart({ days, baseline, realCash, targetDate, minimumCash, active, onHover, onSelect }: Props) {
  const { ticks, percent } = cashScale([...days, ...(baseline ?? [])].map((d) => d.cash).concat(minimumCash))
  const activeIndex = days.findIndex((d) => d.date === active)
  const current = days[activeIndex]
  const isBelow = current !== undefined && current.cash < 0 && percent(current.cash) > 15
  const targetIndex = days.findIndex((d) => d.date === targetDate)
  const labelEvery = days.length > 20 ? 5 : 3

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
                  className={barClass(day, targetDate, minimumCash)}
                  style={{ bottom: `${from}%`, height: `${percent(Math.max(0, day.cash)) - from}%` }}
                >
                  {index === 0 && day.cash > 0 && realCash > 0 && (
                    <i className="real" style={{ height: `${Math.min(1, realCash / day.cash) * 100}%` }} />
                  )}
                </i>
                {baseline?.[index] && <i className="before" style={{ bottom: `${percent(baseline[index].cash)}%` }} />}
                {isLabelled && <span className={day.date === targetDate ? 'date is-target' : 'date'}>{shortDate(day.date)}</span>}
              </div>
            )
          })}
        </div>
        {current && (
          <p
            className={`bubble ${active === targetDate ? (current.cash >= minimumCash ? 'bubble-enough' : 'bubble-short') : ''}`}
            style={{
              left: `${((activeIndex + 0.5) / days.length) * 100}%`,
              // Di bawah batang kas negatif, supaya batang hari sebelumnya tidak tertutup.
              ...(isBelow
                ? { top: `${100 - percent(current.cash)}%` }
                : { bottom: `${percent(Math.max(0, current.cash, baseline?.[activeIndex]?.cash ?? 0))}%` }),
              // Balon ikut bergeser ke dalam di dekat tepi, supaya tidak terpotong.
              translate: `${-((activeIndex + 0.5) / days.length) * 100}% 0`,
            }}
          >
            {shortDate(active)} <b>{compactRupiah(current.cash)}</b>
          </p>
        )}
      </div>
    </div>
  )
}

function barClass(day: DailyCash, targetDate: string, minimumCash: number) {
  const direction = day.cash < 0 ? 'bar bar-down' : 'bar'
  if (day.date === targetDate) return `${direction} ${day.cash >= minimumCash ? 'bar-enough' : 'bar-short'}`
  return day.cash < minimumCash ? `${direction} bar-below` : direction
}
