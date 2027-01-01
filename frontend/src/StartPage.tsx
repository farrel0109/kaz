import { useEffect, useState } from 'react'
import { type DailyCash, getBusinessOptions } from './api'
import { LoginForm, NewBusinessForm } from './BusinessForms'
import { CashChart } from './CashChart'
import { rupiah, shortDate, signedRupiah } from './format'

/** Skenario acuan di docs/rancangan.md, sama dengan data yang dibuat untuk sesi demo. */
const openingCash = 20_000_000
const example: { label: string; flows: [day: number, amount: number][] }[] = [
  { label: 'Uang masuk yang diperkirakan', flows: [[18, 8_000_000]] },
  { label: 'Operasional', flows: [[15, -4_000_000]] },
  { label: 'Bayar dua PO ke supplier', flows: [[20, -12_000_000], [22, -6_000_000]] },
  { label: 'Gaji karyawan', flows: [[25, -18_000_000]] },
]
const start = 10
const target = 25
const flows = example.flatMap((row) => row.flows)
const days: DailyCash[] = Array.from({ length: target - start + 1 }, (_, i) => {
  const cash = flows.filter(([day]) => day <= start + i).reduce((sum, [, amount]) => sum + amount, openingCash)
  return { date: `2027-01-${start + i}`, cash, certainCash: cash, certainAndPromisedCash: cash }
})
const targetDate = days[days.length - 1].date

interface Props {
  isOpening: boolean
  notice: string | null
  onOpenDemo: () => void
  onCreated: (code: string) => void
  onLoggedIn: (token: string) => void
}

export function StartPage({ isOpening, notice, onOpenDemo, onCreated, onLoggedIn }: Props) {
  const [form, setForm] = useState<'create' | 'login' | null>(null)
  const [isCreationOpen, setIsCreationOpen] = useState(true)

  useEffect(() => {
    const abort = new AbortController()
    // Jika gagal dibaca, tombolnya tetap ada dan server yang menolak.
    getBusinessOptions(abort.signal).then(
      (options) => setIsCreationOpen(options.isCreationOpen),
      () => {},
    )
    return () => abort.abort()
  }, [])

  return (
    <main className="start">
      <div className="start-intro">
        <p className="brand">KaZ</p>
        <h1>Gaji sebentar lagi jatuh tempo, kas belum cukup.</h1>
        <p>
          KaZ menyusun siapa yang ditagih dan PO mana yang ditunda supaya kas cukup pada waktunya. Setiap aksi menunggu
          keputusan Anda.
        </p>
        <div className="buttons">
          <button type="button" className="button button-main" onClick={onOpenDemo} disabled={isOpening}>
            {isOpening ? 'Menyiapkan demo…' : 'Coba demo'}
          </button>
          {isCreationOpen && (
            <button type="button" className="button" aria-expanded={form === 'create'} onClick={() => setForm('create')}>
              Mulai untuk usaha saya
            </button>
          )}
          <button type="button" className="button" aria-expanded={form === 'login'} onClick={() => setForm('login')}>
            Masuk dengan kode
          </button>
        </div>
        <p className="small">
          Demo langsung terbuka, semua nama dan angkanya fiktif.{' '}
          {isCreationOpen ? 'Usaha Anda sendiri dibuka dengan kode, tanpa email atau nomor HP.' : 'Pembuatan usaha baru sedang ditutup.'}
        </p>
        <p className="notice" role="alert" hidden={!notice}>
          {notice}
        </p>
      </div>

      {form === 'create' && <NewBusinessForm onCreated={onCreated} onCancel={() => setForm(null)} />}
      {form === 'login' && <LoginForm onOpen={onLoggedIn} onCancel={() => setForm(null)} />}
      {form === null && (
        <section className="panel example" aria-labelledby="example-title">
          <h2 id="example-title">
            Kasus di demo, {start} sampai {shortDate(targetDate)}
          </h2>
          <CashChart days={days} baseline={null} realCash={openingCash} targetDate={targetDate} minimumCash={0} active={targetDate} />
          <dl className="sums">
            <div>
              <dt>Kas hari ini</dt>
              <dd>{rupiah(openingCash)}</dd>
            </div>
            {example.map(({ label, flows: own }) => (
              <div key={label}>
                <dt>{label}</dt>
                <dd>{signedRupiah(own.reduce((sum, [, amount]) => sum + amount, 0))}</dd>
              </div>
            ))}
            <div className="sums-total">
              <dt>Sisa kas</dt>
              <dd className="is-short">{rupiah(days[days.length - 1].cash)}</dd>
            </div>
          </dl>
        </section>
      )}
    </main>
  )
}
