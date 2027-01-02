import { Icon, type IconName } from './Icon'
import type { PageId } from './pages'

const pages: { id: PageId; label: string; icon: IconName }[] = [
  { id: 'ringkasan', label: 'Ringkasan', icon: 'home' },
  { id: 'kas', label: 'Kas harian', icon: 'cash' },
  { id: 'rencana', label: 'Rencana', icon: 'actions' },
  { id: 'catatan', label: 'Catatan', icon: 'records' },
]

interface Props {
  page: PageId
  /** Tanpa target yang berjalan, belum ada kas harian dan rencana. */
  hasGoal: boolean
  /** Jumlah hal yang menunggu keputusan pemilik di tiap halaman. */
  waiting: Partial<Record<PageId, number>>
  unpaidInvoices: number
  unpaidOrders: number
  onLeave: () => void
}

/** Pindah antarhalaman dashboard. */
export function Rail({ page, hasGoal, waiting, unpaidInvoices, unpaidOrders, onLeave }: Props) {
  return (
    <nav className="rail" aria-label="Halaman">
      <p className="brand">KaZ</p>
      <ul>
        {pages
          .filter(({ id }) => hasGoal || id === 'ringkasan' || id === 'catatan')
          .map(({ id, label, icon }) => (
            <li key={id}>
              <a href={`#${id}`} aria-current={page === id ? 'page' : undefined}>
                <Icon name={icon} />
                <span>{label}</span>
                {waiting[id] ? (
                  <span className="badge">
                    {waiting[id]}
                    <span className="sr-only"> menunggu keputusan</span>
                  </span>
                ) : null}
              </a>
            </li>
          ))}
      </ul>
      <div className="rail-records">
        <p className="small">Catatan usaha</p>
        <p className={unpaidInvoices > 0 ? 'is-open' : undefined}>{unpaidInvoices} tagihan belum dibayar</p>
        <p className={unpaidOrders > 0 ? 'is-open' : undefined}>{unpaidOrders} PO belum dibayar</p>
      </div>
      <button type="button" className="leave" onClick={onLeave}>
        <Icon name="leave" />
        Keluar
      </button>
    </nav>
  )
}
