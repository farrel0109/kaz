import { rupiah, signedRupiah } from './format'

/** Skenario acuan di docs/rancangan.md, sama dengan data yang dibuat untuk sesi demo. */
const example = [
  ['Uang masuk yang diperkirakan', 8_000_000],
  ['Operasional', -4_000_000],
  ['Bayar dua PO ke supplier', -18_000_000],
  ['Gaji karyawan', -18_000_000],
] as const
const openingCash = 20_000_000

interface Props {
  isOpening: boolean
  notice: string | null
  onOpen: () => void
}

export function StartPage({ isOpening, notice, onOpen }: Props) {
  const total = example.reduce((sum, [, amount]) => sum + amount, openingCash)
  return (
    <main className="start">
      <div className="start-intro">
        <p className="brand">KaZ</p>
        <h1>Gaji sebentar lagi jatuh tempo, kas belum cukup.</h1>
        <p>
          KaZ menyusun siapa yang ditagih dan PO mana yang ditunda supaya kas cukup pada waktunya. Setiap aksi menunggu
          keputusan Anda.
        </p>
        <button type="button" className="button button-main" onClick={onOpen} disabled={isOpening}>
          {isOpening ? 'Menyiapkan demo…' : 'Coba demo'}
        </button>
        <p className="small">Tanpa login. Semua nama dan angka fiktif.</p>
        <p className="notice" role="alert" hidden={!notice}>
          {notice}
        </p>
      </div>

      <section className="sheet example" aria-labelledby="example-title">
        <h2 id="example-title">Kasus di demo, 10 sampai 25 Januari</h2>
        <dl className="sums">
          <div>
            <dt>Kas hari ini</dt>
            <dd>{rupiah(openingCash)}</dd>
          </div>
          {example.map(([label, amount]) => (
            <div key={label}>
              <dt>{label}</dt>
              <dd>{signedRupiah(amount)}</dd>
            </div>
          ))}
          <div className="sums-total">
            <dt>Sisa kas</dt>
            <dd className="is-short">{rupiah(total)}</dd>
          </div>
        </dl>
      </section>
    </main>
  )
}
