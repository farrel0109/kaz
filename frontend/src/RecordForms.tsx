import { type FormEvent, type ReactNode, useId, useState } from 'react'
import type { CashEntry, Client, Invoice, PurchaseOrder } from './api'
import { certaintyText, parseRupiah, plainNumber, rupiah } from './format'
import { useSend } from './useSend'

interface FormProps {
  client: Client
  today: string
  isLocked: boolean
  onSaved: (message: string) => Promise<void>
  onCancel: () => void
}

const NEW = 'new'
const BAD_AMOUNT = 'Tulis nominal dalam rupiah tanpa koma, misalnya 7.000.000.'
const NAME_LENGTH = 60

export function InvoiceForm({ client, isLocked, onSaved, onCancel, invoices }: FormProps & { invoices: Invoice[] }) {
  const customers = unique(invoices.map((i) => [i.customerId, i.customerName]))
  const [customerId, setCustomerId] = useState(customers[0]?.[0] ?? NEW)
  const { isSending, error, setError, send } = useSend()

  function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const { text, whole } = read(event.currentTarget)
    const amount = parseRupiah(text('amount'))
    if (amount === null) return setError(BAD_AMOUNT)
    const newCustomer = customerId === NEW ? { name: text('name'), avgDaysLate: whole('avgDaysLate') } : null
    void send(async () => {
      await client.addInvoice({ customerId: newCustomer ? null : customerId, newCustomer, amount, dueDate: text('dueDate') })
      await onSaved(`Invoice ${rupiah(amount)} tersimpan.`)
    })
  }

  return (
    <Slip title="Invoice baru" save="Simpan invoice" {...{ isSending, isLocked, error, onCancel }} onSubmit={save}>
      <Party label="Pelanggan" newLabel="Pelanggan baru" parties={customers} value={customerId} onChange={setCustomerId} />
      {customerId === NEW && (
        <>
          <Field label="Nama pelanggan baru">{(id) => <input id={id} name="name" maxLength={NAME_LENGTH} required />}</Field>
          <Field label="Biasanya telat bayar berapa hari?" hint="Isi 0 jika selalu tepat waktu.">
            {(id, hintId) => <input id={id} aria-describedby={hintId} name="avgDaysLate" type="number" min={0} max={365} required />}
          </Field>
        </>
      )}
      <Amount />
      <Field label="Jatuh tempo">{(id) => <input id={id} name="dueDate" type="date" required />}</Field>
    </Slip>
  )
}

export function PurchaseOrderForm({ client, isLocked, onSaved, onCancel, purchaseOrders }: FormProps & { purchaseOrders: PurchaseOrder[] }) {
  const suppliers = unique(purchaseOrders.map((p) => [p.supplierId, p.supplierName]))
  const [supplierId, setSupplierId] = useState(suppliers[0]?.[0] ?? NEW)
  const { isSending, error, setError, send } = useSend()

  function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const { text, whole, isChecked } = read(event.currentTarget)
    const amount = parseRupiah(text('amount'))
    if (amount === null) return setError(BAD_AMOUNT)
    const newSupplier = supplierId === NEW ? { name: text('name'), allowsPartialPayment: isChecked('allowsPartialPayment') } : null
    void send(async () => {
      await client.addPurchaseOrder({
        supplierId: newSupplier ? null : supplierId,
        newSupplier,
        amount,
        payDate: text('payDate'),
        stockDaysLeft: whole('stockDaysLeft'),
        isBestSeller: isChecked('isBestSeller'),
        isShipped: isChecked('isShipped'),
      })
      await onSaved(`PO ${rupiah(amount)} tersimpan.`)
    })
  }

  return (
    <Slip title="PO baru" save="Simpan PO" {...{ isSending, isLocked, error, onCancel }} onSubmit={save}>
      <Party label="Supplier" newLabel="Supplier baru" parties={suppliers} value={supplierId} onChange={setSupplierId} />
      {supplierId === NEW && (
        <>
          <Field label="Nama supplier baru">{(id) => <input id={id} name="name" maxLength={NAME_LENGTH} required />}</Field>
          <Check name="allowsPartialPayment" label="Supplier ini mau dibayar sebagian" />
        </>
      )}
      <Amount />
      <Field label="Tanggal bayar">{(id) => <input id={id} name="payDate" type="date" required />}</Field>
      <Field label="Sisa stok barang ini (hari)">
        {(id) => <input id={id} name="stockDaysLeft" type="number" min={0} max={365} required />}
      </Field>
      <Check name="isBestSeller" label="Barang terlaris" />
      <Check name="isShipped" label="Barang sudah dikirim, jadi PO tidak bisa ditunda" />
    </Slip>
  )
}

export function CashForm({ client, today, isLocked, onSaved, onCancel }: FormProps) {
  const [direction, setDirection] = useState<CashEntry['direction']>('In')
  const { isSending, error, setError, send } = useSend()

  function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const { text } = read(event.currentTarget)
    const amount = parseRupiah(text('amount'))
    if (amount === null) return setError(BAD_AMOUNT)
    // Pengeluaran selalu dihitung pasti, supaya kas pasti tidak terlihat lebih besar dari kenyataan.
    const certainty = direction === 'Out' ? 'Certain' : (text('certainty') as CashEntry['certainty'])
    void send(async () => {
      await client.addCashForecast({ direction, amount, entryDate: text('entryDate'), category: text('category'), certainty })
      await onSaved(`Perkiraan kas ${direction === 'In' ? 'masuk' : 'keluar'} ${rupiah(amount)} tersimpan.`)
    })
  }

  return (
    <Slip title="Perkiraan kas baru" save="Simpan perkiraan" {...{ isSending, isLocked, error, onCancel }} onSubmit={save}>
      <Field label="Jenis">
        {(id) => (
          <select id={id} value={direction} onChange={(e) => setDirection(e.target.value as CashEntry['direction'])} autoFocus>
            <option value="In">Kas masuk</option>
            <option value="Out">Kas keluar</option>
          </select>
        )}
      </Field>
      <Field label="Kategori">
        {(id) => <input id={id} name="category" maxLength={NAME_LENGTH} placeholder="Misalnya: sewa gudang" required />}
      </Field>
      <Amount />
      <Field label="Tanggal">{(id) => <input id={id} name="entryDate" type="date" min={today} required />}</Field>
      {direction === 'In' && (
        <Field label="Seberapa pasti?">
          {(id) => (
            <select id={id} name="certainty" defaultValue="Uncertain">
              {Object.entries(certaintyText).map(([value, label]) => (
                <option key={value} value={value}>
                  {label}
                </option>
              ))}
            </select>
          )}
        </Field>
      )}
    </Slip>
  )
}

interface SlipProps {
  title: string
  save: string
  isSending: boolean
  isLocked: boolean
  error: string | null
  onSubmit: (event: FormEvent<HTMLFormElement>) => void
  onCancel: () => void
  children: ReactNode
}

function Slip({ title, save, isSending, isLocked, error, onSubmit, onCancel, children }: SlipProps) {
  const id = useId()
  return (
    <form className="slip" onSubmit={onSubmit} aria-labelledby={id}>
      <h4 id={id}>{title}</h4>
      <div className="fields">{children}</div>
      <p className="notice" role="alert" hidden={!error}>
        {error}
      </p>
      <div className="buttons">
        <button type="submit" className="button button-main" disabled={isSending || isLocked}>
          {isSending ? 'Menyimpan…' : save}
        </button>
        <button type="button" className="button button-plain" disabled={isSending} onClick={onCancel}>
          Batal
        </button>
      </div>
    </form>
  )
}

interface FieldProps {
  label: string
  hint?: string
  children: (id: string, hintId: string | undefined) => ReactNode
}

function Field({ label, hint, children }: FieldProps) {
  const id = useId()
  const hintId = hint && `${id}-hint`
  return (
    <div className="field">
      <label htmlFor={id}>{label}</label>
      {children(id, hintId)}
      {hint && (
        <p id={hintId} className="small">
          {hint}
        </p>
      )}
    </div>
  )
}

function Amount() {
  return (
    <Field label="Nominal (Rp)">
      {(id) => (
        <input
          id={id}
          name="amount"
          inputMode="numeric"
          placeholder="7.000.000"
          autoComplete="off"
          required
          onBlur={(event) => {
            const amount = parseRupiah(event.target.value)
            if (amount !== null) event.target.value = plainNumber(amount)
          }}
        />
      )}
    </Field>
  )
}

function Check({ name, label }: { name: string; label: string }) {
  return (
    <label className="check">
      <input type="checkbox" name={name} />
      {label}
    </label>
  )
}

interface PartyProps {
  label: string
  newLabel: string
  parties: [string, string][]
  value: string
  onChange: (id: string) => void
}

function Party({ label, newLabel, parties, value, onChange }: PartyProps) {
  return (
    <Field label={label}>
      {(id) => (
        <select id={id} value={value} onChange={(event) => onChange(event.target.value)} autoFocus>
          {parties.map(([partyId, name]) => (
            <option key={partyId} value={partyId}>
              {name}
            </option>
          ))}
          <option value={NEW}>{newLabel}…</option>
        </select>
      )}
    </Field>
  )
}

const unique = (parties: [string, string][]) => [...new Map(parties)].sort((a, b) => a[1].localeCompare(b[1], 'id'))

function read(form: HTMLFormElement) {
  const data = new FormData(form)
  const text = (name: string) => String(data.get(name) ?? '').trim()
  return { text, whole: (name: string) => Number(text(name)), isChecked: (name: string) => data.has(name) }
}
