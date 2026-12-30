import { type RefObject, useMemo, useState } from 'react'
import type { CashSummary, Dashboard, Plan, Projection, Records } from './api'
import { CashChart } from './CashChart'
import { cashEvents, countedActions, realCash } from './cashDays'
import { DayPanel } from './DayPanel'
import { rupiah, shortDate, withMinus } from './format'

interface Props {
  data: Dashboard
  records: Records
  /** Kosong jika belum ada rencana, atau rencananya tidak berlaku lagi. */
  plan: Plan | undefined
  withoutAction: Projection | null
  withPlan: Projection | null
  headingRef: RefObject<HTMLHeadingElement | null>
}

export function CashPanel({ data, records, plan, withoutAction, withPlan, headingRef }: Props) {
  const { goal, today } = data
  // Di HP, batang untuk seluruh proyeksi terlalu tipis, jadi mulai dari rentang pendek.
  const [isFull, setIsFull] = useState(() => window.matchMedia('(min-width: 40rem)').matches)
  const [picked, setPicked] = useState(goal.targetDate)
  const [hovered, setHovered] = useState<string | null>(null)

  const planned = plan ? withPlan : null
  const shown = planned ?? withoutAction
  const actions = useMemo(
    () => (planned ? (countedActions(data.plans, records) ?? []) : []),
    [planned, data.plans, records],
  )
  const events = useMemo(() => cashEvents(records, actions, today), [records, actions, today])

  const cash: CashSummary = plan?.cash ?? data.withoutAction
  const isEnough = cash.status === 'Enough'
  const until = (projection: Projection) => (isFull ? projection.days : projection.days.filter((d) => d.date <= goal.targetDate))

  return (
    <section id="kas" className="panel cash" aria-labelledby="result-title">
      <div className="cash-main">
        <header className="cash-head">
          <div>
            <h2 id="result-title" tabIndex={-1} ref={headingRef}>
              {resultTitle(plan, shortDate(goal.targetDate, true))}
            </h2>
            <p className={isEnough ? 'big-number' : 'big-number is-short'}>{rupiah(cash.atTarget)}</p>
            <p className="status-text">{withMinus(cash.statusText)}</p>
          </div>
          <dl className="compare">
            <div>
              <dt>Kas hari ini, {shortDate(today)}</dt>
              <dd>{rupiah(data.currentCash)}</dd>
            </div>
            {plan?.cash && (
              <div>
                <dt>Tanpa tindakan, {shortDate(goal.targetDate)}</dt>
                <dd className={data.withoutAction.status === 'Enough' ? undefined : 'is-short'}>
                  {rupiah(data.withoutAction.atTarget)}
                </dd>
              </div>
            )}
          </dl>
        </header>

        {plan?.status === 'Infeasible' && (
          <p className="measure">
            Rencana ini tidak punya aksi untuk diputuskan. Pertimbangkan tanggal target lain, batas minimum yang lebih rendah, atau
            tambahan dana.
          </p>
        )}

        {shown ? (
          <>
            <div className="chart-bar">
              <ul className="legend">
                <li>
                  <i className="key key-real" /> Kas nyata
                </li>
                <li>
                  <i className="key" /> {planned ? 'Perkiraan dengan rencana' : 'Perkiraan tanpa tindakan'}
                </li>
                {planned && (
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
              baseline={planned && withoutAction ? until(withoutAction) : null}
              realCash={realCash(records)}
              targetDate={goal.targetDate}
              minimumCash={goal.minimumCash}
              active={hovered ?? picked}
              onHover={setHovered}
              onSelect={setPicked}
            />
          </>
        ) : (
          <p className="notice" role="status">
            Grafik harian belum bisa dimuat. Angka di atas tetap berlaku. Muat ulang halaman untuk mencoba lagi.
          </p>
        )}

        {plan && (
          <ul className="warnings" aria-label="Peringatan">
            <li className={cash.isLowestAfterTargetBelowMinimum ? 'is-short' : undefined}>
              {cash.isLowestAfterTargetBelowMinimum ? 'Setelah target, kas turun sampai ' : 'Titik terendah setelah target '}
              {rupiah(cash.lowestAfterTarget)} pada {shortDate(cash.lowestAfterTargetDate)}.
            </li>
            {cash.warnings.map((warning) => (
              <li key={warning}>{withMinus(warning)}</li>
            ))}
          </ul>
        )}
      </div>

      {shown && (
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
      )}
    </section>
  )
}

function resultTitle(plan: Plan | undefined, date: string) {
  if (!plan?.cash) return `Kas ${date} tanpa tindakan`
  if (plan.status === 'Infeasible') return `Kas terbaik yang mungkin pada ${date}`
  if (plan.status === 'Rejected') return `Kas ${date} tanpa aksi yang Anda tolak`
  return `Kas ${date} dengan rencana versi ${plan.version}`
}
