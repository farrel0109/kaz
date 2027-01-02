import { type CSSProperties, type ReactNode, type RefObject, useState } from 'react'
import type { CashSummary, Dashboard, Plan, Projection } from './api'
import { rupiah, shortDate, withMinus } from './format'
import { useCountedCash } from './useCountedCash'

interface CardsProps {
  title: string
  atTarget: number
  /** Hanya di halaman awal: kas tanpa tindakan, lalu bergerak ke hasil rencana. */
  before?: { cash: number; title: string; statusText: string }
  minimumCash: number
  isEnough: boolean
  statusText: string
  others: { label: string; amount: number; note: string; isShort?: boolean }[]
}

/** Kas pada tanggal target selalu paling besar. Angka lain hanya pembanding. */
export function ResultCards({ title, atTarget, before, minimumCash, isEnough, statusText, others }: CardsProps) {
  const { shown, ref } = useCountedCash(atTarget, before?.cash, before && 1100)
  // Ukuran hurufnya muat untuk angka lama dan angka baru, jadi tidak keluar kartu atau berubah selama angkanya bergerak.
  const [range, setRange] = useState({ from: before?.cash ?? atTarget, to: atTarget })
  if (range.to !== atTarget) setRange({ from: range.to, to: atTarget })
  const length = Math.max(rupiah(range.from).length, rupiah(range.to).length)
  // Selama bergerak, warnanya mengikuti angka yang sedang tampil.
  const isBelow = shown === atTarget ? !isEnough : shown < minimumCash
  const caption = before && shown !== atTarget && isBelow ? before : { title, statusText }

  return (
    <div className="results">
      <div className={isBelow ? 'result-main is-below' : 'result-main'}>
        <h2>{caption.title}</h2>
        <p className="big-number" style={{ '--length': length } as CSSProperties}>
          <span ref={ref} aria-hidden="true">
            {rupiah(shown)}
          </span>
          <span className="sr-only">{rupiah(atTarget)}</span>
        </p>
        <p>{caption.statusText}</p>
      </div>
      <dl className="result-others">
        {others.map(({ label, amount, note, isShort }) => (
          <div key={label}>
            <dt>{label}</dt>
            <dd className={isShort ? 'is-short' : undefined}>{rupiah(amount)}</dd>
            <dd className="small">{note}</dd>
          </div>
        ))}
      </dl>
    </div>
  )
}

export function Warnings({ children }: { children: ReactNode }) {
  return (
    <ul className="warnings" aria-label="Peringatan">
      {children}
    </ul>
  )
}

interface Props {
  data: Dashboard
  /** Kosong jika belum ada rencana, atau rencananya tidak berlaku lagi. */
  plan: Plan | undefined
  shown: Projection | null
}

export function ResultPanel({ data, plan, shown }: Props) {
  const { goal, today } = data
  const cash: CashSummary = plan?.cash ?? data.withoutAction
  const onTarget = `Pada ${shortDate(goal.targetDate, true)}`
  const others = [{ label: `Kas hari ini, ${shortDate(today)}`, amount: data.currentCash, note: 'Kas nyata', isShort: data.currentCash < 0 }]
  if (plan?.cash)
    others.push({ label: 'Tanpa tindakan', amount: data.withoutAction.atTarget, note: onTarget, isShort: data.withoutAction.status !== 'Enough' })
  // Jika perkiraan rencana gagal dimuat, angka pastinya bukan milik rencana ini.
  if (shown?.atTarget.cash === cash.atTarget && shown.atTarget.certainCash !== cash.atTarget)
    others.push({
      label: 'Hanya kas pasti',
      amount: shown.atTarget.certainCash,
      note: onTarget,
      isShort: shown.atTarget.certainCash < goal.minimumCash,
    })

  return (
    <ResultCards
      title={resultTitle(plan, shortDate(goal.targetDate, true))}
      atTarget={cash.atTarget}
      minimumCash={goal.minimumCash}
      isEnough={cash.status === 'Enough'}
      statusText={withMinus(cash.statusText)}
      others={others}
    />
  )
}

interface StripProps {
  data: Dashboard
  plan: Plan | undefined
  headingRef: RefObject<HTMLHeadingElement | null>
}

/** Kas pada tanggal target dalam satu baris, supaya tetap terlihat di halaman selain Ringkasan. */
export function ResultStrip({ data, plan, headingRef }: StripProps) {
  const cash: CashSummary = plan?.cash ?? data.withoutAction
  return (
    <div className={cash.status === 'Enough' ? 'strip' : 'strip is-below'}>
      <h2 tabIndex={-1} ref={headingRef}>
        {resultTitle(plan, shortDate(data.goal.targetDate, true))}
      </h2>
      <p className="strip-amount">{rupiah(cash.atTarget)}</p>
    </div>
  )
}

/** Peringatan rencana. Tampil di Ringkasan dan di tempat aksinya diputuskan. */
export function PlanNotes({ plan }: { plan: Plan | undefined }) {
  const cash = plan?.cash
  const fallsAfterTarget = cash?.isLowestAfterTargetBelowMinimum
  const warnings = cash?.warnings ?? []
  if (!cash || (!fallsAfterTarget && warnings.length === 0)) return null
  return (
    <Warnings>
      {fallsAfterTarget && (
        <li>
          Setelah target, kas turun sampai {rupiah(cash.lowestAfterTarget)} pada {shortDate(cash.lowestAfterTargetDate)}.
        </li>
      )}
      {warnings.map((warning) => (
        <li key={warning}>{withMinus(warning)}</li>
      ))}
    </Warnings>
  )
}

function resultTitle(plan: Plan | undefined, date: string) {
  if (!plan?.cash) return `Kas ${date} tanpa tindakan`
  if (plan.status === 'Infeasible') return `Kas terbaik yang mungkin pada ${date}`
  if (plan.status === 'Rejected') return `Kas ${date} tanpa aksi yang Anda tolak`
  return `Kas ${date} dengan rencana versi ${plan.version}`
}
