import { CashChart } from './CashChart'
import { atTarget, collected, openingCash, postponed, targetDate, today, withoutAction, withPlan } from './demoCase'
import { rupiah, shortDate, signedRupiah } from './format'
import { ResultCards, Warnings } from './ResultPanel'

const before = atTarget(withoutAction).cash
const { cash: after, certainCash: certain } = atTarget(withPlan)
const target = shortDate(targetDate)
const onTarget = `Pada ${shortDate(targetDate, true)}`

/** Gambar dashboard dari komponen yang sama dengan halaman aslinya. Tidak bisa diklik, dan isinya dijelaskan di bagian lain. */
export function DemoPreview() {
  return (
    <div className="preview" aria-hidden="true" inert>
      <div className="preview-head">
        <p className="preview-title">Gaji tanggal 25 harus terbayar</p>
        <p className="pill">Data fiktif</p>
      </div>
      <ResultCards
        title={`Kas ${shortDate(targetDate, true)} dengan rencana`}
        atTarget={after}
        from={before}
        isEnough
        statusText={`Kas pada ${shortDate(targetDate, true)} cukup, sisanya ${rupiah(after)}.`}
        others={[
          { label: `Kas hari ini, ${shortDate(today)}`, amount: openingCash, note: 'Kas nyata' },
          { label: 'Tanpa tindakan', amount: before, note: onTarget, isShort: true },
          { label: 'Hanya kas pasti', amount: certain, note: onTarget, isShort: true },
        ]}
      />
      <Warnings>
        <li>
          Hasil ini bergantung pada kas yang belum pasti. Kas pasti pada {shortDate(targetDate, true)} hanya {rupiah(certain)}.
        </li>
      </Warnings>
      <div className="preview-work">
        <div className="panel">
          <p className="preview-title">Aksi di rencana</p>
          <p className="ledger-line">
            <span>Tanpa tindakan</span>
            <span className="amount is-short">{rupiah(before)}</span>
          </p>
          <p className="ledger-line">
            <span>Tagih Toko X</span>
            <span className="amount">{signedRupiah(collected)}</span>
          </p>
          <p className="ledger-line">
            <span>Tunda PO Supplier B</span>
            <span className="amount">{signedRupiah(postponed)}</span>
          </p>
          <p className="ledger-line ledger-total">
            <span>Jumlah kas {target}</span>
            <span className="amount">{rupiah(after)}</span>
          </p>
        </div>
        <div className="panel">
          <p className="preview-title">Kas harian</p>
          <DemoChart />
        </div>
      </div>
    </div>
  )
}

export function DemoChart() {
  return (
    <CashChart days={withPlan} baseline={withoutAction} realCash={openingCash} targetDate={targetDate} minimumCash={0} active={targetDate} />
  )
}
