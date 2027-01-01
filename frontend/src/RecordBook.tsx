import { type ReactNode, useId, useState } from 'react'
import type { CashEntry, Client, Invoice, PurchaseOrder, Records } from './api'
import { certaintyText, rupiah, shortDate, signedRupiah } from './format'
import { MarkPaid } from './MarkPaid'
import { CashForm, InvoiceForm, PurchaseOrderForm } from './RecordForms'
import { SupplierAnswer } from './SupplierAnswer'

interface Props {
  client: Client
  records: Records
  today: string
  isDemo: boolean
  /** Aksi yang kartunya sudah tampil di atas, jadi jawaban supplier tidak ditanyakan dua kali. */
  shownActionIds: Set<string>
  onChanged: () => Promise<unknown>
}

/** Daftar data yang dibaca agen, beserta form tambah dan tombol "Sudah dibayar". */
export function RecordBook({ client, records, today, isDemo, shownActionIds, onChanged }: Props) {
  const { invoices, purchaseOrders, cashEntries } = records
  const todayText = `${shortDate(today, true)}, ${isDemo ? 'hari ini menurut data Anda' : 'hari ini'}`
  const shared = { client, todayText, onChanged }
  const form = (close: () => void, onSaved: (message: string) => Promise<void>) => ({ client, today, onSaved, onCancel: close })
  return (
    <section id="catatan" className="records" aria-labelledby="records-title">
      <h2 id="records-title">Catatan usaha</h2>

      <Group
        title="Invoice pelanggan"
        note="Belum dihitung di kas sampai ditagih lewat rencana atau dibayar."
        addLabel="Tambah invoice"
        empty={invoices.length === 0 && 'Belum ada invoice.'}
        onChanged={onChanged}
        form={(close, onSaved) => <InvoiceForm {...form(close, onSaved)} invoices={invoices} />}
      >
        {invoices.map((invoice) => (
          <InvoiceRow key={invoice.id} invoice={invoice} {...shared} />
        ))}
      </Group>

      <Group
        title="PO ke supplier"
        note="Dihitung sebagai kas keluar pada tanggal bayarnya."
        addLabel="Tambah PO"
        empty={purchaseOrders.length === 0 && 'Belum ada PO.'}
        onChanged={onChanged}
        form={(close, onSaved) => <PurchaseOrderForm {...form(close, onSaved)} purchaseOrders={purchaseOrders} isDemo={isDemo} />}
      >
        {purchaseOrders.map((po) => (
          <PurchaseOrderRow key={po.id} po={po} today={today} shownActionIds={shownActionIds} {...shared} />
        ))}
      </Group>

      <Group
        title="Kas masuk dan keluar"
        note="Di luar invoice dan PO yang belum dibayar."
        addLabel="Tambah perkiraan kas"
        empty={cashEntries.length === 0 && 'Belum ada kas masuk atau keluar.'}
        onChanged={onChanged}
        form={(close, onSaved) => <CashForm {...form(close, onSaved)} />}
      >
        {cashEntries.map((entry) => (
          <CashRow key={entry.id} entry={entry} />
        ))}
      </Group>
    </section>
  )
}

interface GroupProps {
  title: string
  note: string
  addLabel: string
  /** Kalimat pengganti daftar yang masih kosong. */
  empty: string | false
  onChanged: () => Promise<unknown>
  form: (close: () => void, onSaved: (message: string) => Promise<void>) => ReactNode
  children: ReactNode
}

function Group({ title, note, addLabel, empty, onChanged, form, children }: GroupProps) {
  const id = useId()
  const [isAdding, setIsAdding] = useState(false)
  const [saved, setSaved] = useState<string | null>(null)

  async function finish(message: string) {
    await onChanged()
    setIsAdding(false)
    setSaved(message)
  }

  return (
    <section className="panel record-group" aria-labelledby={id}>
      <h3 id={id}>{title}</h3>
      <p className="small">{note}</p>
      {empty ? <p>{empty}</p> : <ul>{children}</ul>}
      {saved && (
        <p role="status" tabIndex={-1} ref={focusOnMount}>
          {saved}
        </p>
      )}
      {isAdding ? (
        form(() => setIsAdding(false), finish)
      ) : (
        <div className="buttons">
          <button
            type="button"
            className="button"
            onClick={() => {
              setSaved(null)
              setIsAdding(true)
            }}
          >
            {addLabel}
          </button>
        </div>
      )}
    </section>
  )
}

/** Form hilang setelah disimpan, jadi fokus keyboard dipindahkan ke kabarnya. */
const focusOnMount = (element: HTMLElement | null) => element?.focus()

interface RowProps {
  client: Client
  todayText: string
  onChanged: () => Promise<unknown>
}

function InvoiceRow({ invoice, client, todayText, onChanged }: RowProps & { invoice: Invoice }) {
  const isPaid = invoice.status === 'Paid'
  return (
    <li className="action">
      <div className="action-head">
        <h4>{invoice.customerName}</h4>
        <p className="amount">{rupiah(isPaid ? invoice.amount : invoice.remainingAmount)}</p>
      </div>
      <ul className="facts">
        <li>Jatuh tempo {shortDate(invoice.dueDate, true)}</li>
        {invoice.promisedDate && !isPaid && <li>Janji bayar {shortDate(invoice.promisedDate, true)}</li>}
        {invoice.paidAmount > 0 && !isPaid && <PartlyPaid {...invoice} />}
      </ul>
      <MarkPaid
        isPaid={isPaid}
        name={`invoice ${invoice.customerName}`}
        question={`${invoice.customerName} sudah membayar ${rupiah(invoice.remainingAmount)}?`}
        partialQuestion={`${invoice.customerName} baru membayar berapa?`}
        effect={`Dicatat sebagai kas masuk pada ${todayText}. Tidak bisa dibatalkan.`}
        remaining={invoice.remainingAmount}
        onPay={(amount) => client.pay('invoices', invoice.id, amount, invoice.remainingAmount)}
        onChanged={onChanged}
      />
    </li>
  )
}

const PartlyPaid = ({ paidAmount, amount }: Pick<Invoice, 'paidAmount' | 'amount'>) => (
  <li>
    Sudah dibayar {rupiah(paidAmount)} dari {rupiah(amount)}
  </li>
)

function PurchaseOrderRow({
  po,
  client,
  today,
  todayText,
  shownActionIds,
  onChanged,
}: RowProps & { po: PurchaseOrder; today: string; shownActionIds: Set<string> }) {
  const isPaid = po.status === 'Paid'
  return (
    <li className="action">
      <div className="action-head">
        <h4>{po.supplierName}</h4>
        <p className="amount">{rupiah(isPaid ? po.amount : po.remainingAmount)}</p>
      </div>
      <ul className="facts">
        {po.isBestSeller && <li className="tag">Barang terlaris</li>}
        {po.isScheduleAgreed && !isPaid && <li className="tag">Disepakati supplier</li>}
        {po.schedule.map((due) => (
          <li key={due.date}>
            {po.schedule.length > 1 ? `${rupiah(due.amount)} pada` : 'Jadwal bayar'} {shortDate(due.date, true)}
          </li>
        ))}
        {po.paidAmount > 0 && !isPaid && <PartlyPaid {...po} />}
        <li>Sisa stok {po.stockDaysLeft} hari</li>
        <li>{po.isShipped ? 'Barang sudah dikirim' : 'Barang belum dikirim'}</li>
      </ul>
      {po.supplierRequest && !shownActionIds.has(po.supplierRequest.actionId) && (
        <>
          <p className="small">
            {po.supplierRequest.type === 'PARTIAL_PAY_PO' ? 'Permintaan bayar separuh' : 'Permintaan penundaan'} dari target sebelumnya belum
            dijawab.
          </p>
          <SupplierAnswer client={client} request={po.supplierRequest} supplierName={po.supplierName} today={today} onChanged={onChanged} />
        </>
      )}
      <MarkPaid
        isPaid={isPaid}
        name={`PO ${po.supplierName}`}
        question={`PO ${po.supplierName} sudah Anda bayar ${po.paidAmount > 0 ? 'lunas' : 'penuh'}, ${rupiah(po.remainingAmount)}?`}
        partialQuestion={`Berapa yang sudah Anda bayar untuk PO ${po.supplierName}?`}
        effect={`Dicatat sebagai kas keluar pada ${todayText}. Tidak bisa dibatalkan.`}
        remaining={po.remainingAmount}
        onPay={(amount) => client.pay('purchase-orders', po.id, amount, po.remainingAmount)}
        onChanged={onChanged}
      />
    </li>
  )
}

function CashRow({ entry }: { entry: CashEntry }) {
  return (
    <li className="action">
      <div className="action-head">
        <h4>{entry.category}</h4>
        <p className="amount">{signedRupiah(entry.direction === 'In' ? entry.amount : -entry.amount)}</p>
      </div>
      <ul className="facts">
        <li className="tag">{entry.isForecast ? 'Perkiraan' : 'Kas nyata'}</li>
        {entry.isForecast && <li>{certaintyText[entry.certainty]}</li>}
        <li>{shortDate(entry.entryDate, true)}</li>
      </ul>
    </li>
  )
}
