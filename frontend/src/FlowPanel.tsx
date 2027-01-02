import { type CashEvent, cashFlows } from './cashDays'
import { compactRupiah, shortDate } from './format'

const SHOWN = 6

interface Props {
  events: Map<string, CashEvent[]>
  today: string
  targetDate: string
  /** Kosong jika perkiraannya tanpa rencana. */
  version: number | undefined
}

/** Uang masuk dan keluar terbesar sampai tanggal target, dijumlahkan per nama. */
export function FlowPanel({ events, today, targetDate, version }: Props) {
  const flows = cashFlows(events, targetDate)
  if (flows.length === 0) return null
  const largest = Math.abs(flows[0].amount)
  return (
    <section className="panel flows" aria-labelledby="flows-title">
      <h2 id="flows-title">Uang masuk dan keluar</h2>
      <p className="small">
        {shortDate(today)} sampai {shortDate(targetDate)}, {version === undefined ? 'tanpa tindakan' : `dengan rencana versi ${version}`}
      </p>
      <ul>
        {flows.slice(0, SHOWN).map(({ label, amount }) => (
          <li key={`${label} ${Math.sign(amount)}`}>
            <span>{label}</span>
            <span>{`${amount > 0 ? '+' : ''}${compactRupiah(amount)}`}</span>
            <i className={amount > 0 ? 'is-in' : undefined} style={{ width: `${(Math.abs(amount) / largest) * 100}%` }} />
          </li>
        ))}
      </ul>
      {flows.length > SHOWN && <p className="small">{flows.length - SHOWN} lainnya ada di Catatan usaha.</p>}
    </section>
  )
}
