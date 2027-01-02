import { useState } from 'react'
import type { Dashboard, Plan, Projection } from './api'
import { CashChart } from './CashChart'
import type { CashEvent } from './cashDays'
import { DayPanel } from './DayPanel'
import { rupiah, shortDate } from './format'

interface Props {
  data: Dashboard
  /** Kosong jika belum ada rencana, atau rencananya tidak berlaku lagi. */
  plan: Plan | undefined
  shown: Projection | null
  /** Kas tanpa tindakan sebagai pembanding. Null jika yang ditampilkan memang tanpa tindakan. */
  baseline: Projection | null
  isPlanned: boolean
  events: Map<string, CashEvent[]>
  realCash: number
}

export function CashPanel({ data, plan, shown, baseline, isPlanned, events, realCash }: Props) {
  const { goal } = data
  // Di HP, hari untuk seluruh proyeksi terlalu rapat, jadi mulai dari rentang pendek.
  const [isFull, setIsFull] = useState(false)
  const [picked, setPicked] = useState(goal.targetDate)
  const [hovered, setHovered] = useState<string | null>(null)
  const until = (projection: Projection) => (isFull ? projection.days : projection.days.filter((d) => d.date <= goal.targetDate))

  const note = plan?.cash && !plan.cash.isLowestAfterTargetBelowMinimum && (
    <p className="chart-note">
      Titik terendah setelah target {rupiah(plan.cash.lowestAfterTarget)} pada {shortDate(plan.cash.lowestAfterTargetDate)}.
    </p>
  )

  return (
    <section className="cash" aria-label="Grafik dan rincian kas harian">
      {shown ? (
        <>
          <div className="panel chart-panel">
            <div className="chart-bar">
              <ul className="legend">
                <li>
                  <i className="key key-real" /> Kas nyata
                </li>
                <li>
                  <i className="key" /> {isPlanned ? 'Perkiraan dengan rencana' : 'Perkiraan tanpa tindakan'}
                </li>
                {baseline && (
                  <li>
                    <i className="key key-before" /> Tanpa tindakan
                  </li>
                )}
              </ul>
              <div className="segments" role="group" aria-label="Rentang grafik">
                <button
                  type="button"
                  aria-pressed={!isFull}
                  onClick={() => {
                    setIsFull(false)
                    if (picked > goal.targetDate) setPicked(goal.targetDate)
                  }}
                >
                  Sampai {shortDate(goal.targetDate)}
                </button>
                <button type="button" aria-pressed={isFull} onClick={() => setIsFull(true)}>
                  Sampai {shortDate(shown.days[shown.days.length - 1].date)}
                </button>
              </div>
            </div>
            <CashChart
              days={until(shown)}
              baseline={baseline && until(baseline)}
              realCash={realCash}
              targetDate={goal.targetDate}
              minimumCash={goal.minimumCash}
              active={hovered ?? picked}
              onHover={setHovered}
              onSelect={setPicked}
            />
            {note}
          </div>
          <div className="panel">
            <DayPanel
              days={until(shown)}
              events={events}
              targetDate={goal.targetDate}
              minimumCash={goal.minimumCash}
              active={hovered ?? picked}
              onPick={(date) => {
                setHovered(null)
                setPicked(date)
              }}
            />
          </div>
        </>
      ) : (
        <div className="panel chart-panel">
          <p className="notice" role="status">
            Grafik harian belum bisa dimuat. Angka di atas tetap berlaku. Muat ulang halaman untuk mencoba lagi.
          </p>
          {note}
        </div>
      )}
    </section>
  )
}
