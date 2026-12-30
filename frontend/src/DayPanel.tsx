import type { DailyCash } from './api'
import { type CashEvent, monthCells } from './cashDays'
import { monthTitle, rupiah, shortDate, signedRupiah } from './format'
import { Icon } from './Icon'

const WEEKDAYS = ['Senin', 'Selasa', 'Rabu', 'Kamis', 'Jumat', 'Sabtu', 'Minggu']

interface Props {
  days: DailyCash[]
  events: Map<string, CashEvent[]>
  targetDate: string
  minimumCash: number
  active: string
  onPick: (date: string) => void
}

/** Kalender dan rincian satu hari. Memilih tanggal di sini juga menyorot batangnya di grafik. */
export function DayPanel({ days, events, targetDate, minimumCash, active, onPick }: Props) {
  const index = days.findIndex((d) => d.date === active)
  const day = days[index]
  if (!day) return null

  const month = active.slice(0, 7)
  const inMonth = (value: string) => days.filter((d) => d.date.startsWith(value))
  const months = [...new Set(days.map((d) => d.date.slice(0, 7)))]
  const monthIndex = months.indexOf(month)
  const byDate = new Map(days.map((d) => [d.date, d]))
  const goMonth = (step: number) => {
    const next = months[monthIndex + step]
    if (next) onPick(targetDate.startsWith(next) ? targetDate : inMonth(next)[0].date)
  }

  return (
    <div className="day-panel">
      <div className="calendar">
        <div className="stepper">
          <button type="button" className="round" aria-label="Bulan sebelumnya" disabled={monthIndex <= 0} onClick={() => goMonth(-1)}>
            <Icon name="left" />
          </button>
          <h3>{monthTitle(month)}</h3>
          <button
            type="button"
            className="round"
            aria-label="Bulan berikutnya"
            disabled={monthIndex >= months.length - 1}
            onClick={() => goMonth(1)}
          >
            <Icon name="right" />
          </button>
        </div>
        <div className="month">
          {WEEKDAYS.map((name) => (
            <abbr key={name} title={name}>
              {name[0]}
            </abbr>
          ))}
          {monthCells(month).map((cell, i) => {
            const cash = cell && byDate.get(cell.date)
            if (!cash) return <span key={cell?.date ?? `blank-${i}`} className="outside">{cell?.day}</span>
            const isTarget = cell.date === targetDate
            const hasEvent = events.has(cell.date)
            return (
              <button
                key={cell.date}
                type="button"
                className={isTarget ? `cell ${cash.cash >= minimumCash ? 'cell-enough' : 'cell-short'}` : 'cell'}
                aria-pressed={cell.date === active}
                aria-label={`${shortDate(cell.date)}, kas ${rupiah(cash.cash)}${isTarget ? ', tanggal target' : ''}${hasEvent ? ', ada arus kas' : ''}`}
                onClick={() => onPick(cell.date)}
              >
                {cell.day}
                {hasEvent && <i />}
              </button>
            )
          })}
        </div>
      </div>

      <div className="day" aria-live="polite">
        <div className="stepper">
          <button type="button" className="round" aria-label="Hari sebelumnya" disabled={index === 0} onClick={() => onPick(days[index - 1].date)}>
            <Icon name="left" />
          </button>
          <h3>
            {shortDate(day.date, true)}
            {day.date === targetDate && ', target'}
          </h3>
          <button
            type="button"
            className="round"
            aria-label="Hari berikutnya"
            disabled={index === days.length - 1}
            onClick={() => onPick(days[index + 1].date)}
          >
            <Icon name="right" />
          </button>
        </div>
        <p className={day.cash < minimumCash ? 'day-cash is-short' : 'day-cash'}>{rupiah(day.cash)}</p>
        <ul className="day-events">
          {(events.get(day.date) ?? []).map((event, i) => (
            <li key={i}>
              <span>{event.label}</span>
              <span>{signedRupiah(event.amount)}</span>
            </li>
          ))}
          {!events.has(day.date) && <li>Tidak ada uang masuk atau keluar.</li>}
          {day.certainCash !== day.cash && (
            <li className="day-certain">
              <span>Jika hanya kas pasti</span>
              <span>{rupiah(day.certainCash)}</span>
            </li>
          )}
        </ul>
      </div>
    </div>
  )
}
