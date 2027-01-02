import { type PointerEvent, type ReactNode, useState } from 'react'
import { collectDate, collected, postponedDate, targetDate, withoutAction, withPlan } from './demoCase'
import { DemoChart } from './DemoPreview'
import { rupiah, shortDate, signedRupiah } from './format'

/** Hari di grafik yang dijelaskan oleh setiap contoh: uang tagihan masuk, PO A dibayar, dan PO B seharusnya dibayar. */
const days = { collect: collectDate, supplierA: '2027-01-20', supplierB: '2027-01-22' }

export function Features() {
  const [picked, setPicked] = useState(targetDate)
  const [pointed, setPointed] = useState<string | null>(null)
  const active = pointed ?? picked
  const index = withPlan.findIndex((d) => d.date === active)
  const before = withoutAction[index].cash
  const after = withPlan[index].cash

  /** Contoh yang ditunjuk mouse menggeser grafik di sebelahnya ke harinya. Dengan jari atau keyboard, harinya dipilih lewat penggeser. */
  const pointTo = (date: string) => ({
    onPointerEnter: (event: PointerEvent) => event.pointerType === 'mouse' && setPointed(date),
    onPointerLeave: () => setPointed(null),
  })

  return (
    <ul className="features">
      <li className="glow reveal">
        <h3>Menghitung kas setiap hari</h3>
        <p>Anda melihat hari saat kas mulai kurang, dengan dan tanpa rencana.</p>
        <ul className="legend" aria-hidden="true">
          <li>
            <i className="key key-real" /> Kas nyata
          </li>
          <li>
            <i className="key" /> Perkiraan dengan rencana
          </li>
          <li>
            <i className="key key-before" /> Tanpa tindakan
          </li>
        </ul>
        <DemoChart active={active} onHover={setPointed} onSelect={setPicked} />
        <div className="day-pick">
          <label htmlFor="day-pick">Geser untuk melihat kas {shortDate(active)}</label>
          <input
            id="day-pick"
            type="range"
            max={withPlan.length - 1}
            value={index}
            aria-valuetext={`${shortDate(active)}: ${rupiah(after)} dengan rencana, ${rupiah(before)} tanpa tindakan`}
            onChange={(event) => {
              setPointed(null)
              setPicked(withPlan[Number(event.target.value)].date)
            }}
          />
          <dl>
            <div>
              <dt>Dengan rencana</dt>
              <dd className={after < 0 ? 'is-short' : undefined}>{rupiah(after)}</dd>
            </div>
            <div>
              <dt>Tanpa tindakan</dt>
              <dd className={before < 0 ? 'is-short' : undefined}>{rupiah(before)}</dd>
            </div>
          </dl>
        </div>
      </li>
      <Feature title="Memilih tagihan" text="Agen menjelaskan alasannya untuk setiap tagihan yang diusulkan.">
        <div className="sample" {...pointTo(days.collect)}>
          <SampleHead title="Tagih Toko X" value={signedRupiah(collected)} />
          <p className="tag tag-uncertain">Belum pasti</p>
          <p>Tagihan terbesar yang belum dibayar. Diperkirakan dibayar {shortDate(collectDate)}.</p>
        </div>
      </Feature>
      <Feature title="Menjaga stok" text="PO barang terlaris tidak ditunda sembarangan, supaya toko tidak kehabisan stok.">
        <div className="sample" {...pointTo(days.supplierA)}>
          <SampleHead title="PO Supplier A" value="Tetap dibayar" />
          <p>Barang terlaris, sisa stok 5 hari.</p>
        </div>
        <div className="sample" {...pointTo(days.supplierB)}>
          <SampleHead title="PO Supplier B" value={`Ditunda ke ${shortDate(postponedDate)}`} />
          <p>Sisa stok 45 hari.</p>
        </div>
      </Feature>
      <Feature title="Menyiapkan pesan" text="Draf pesannya sudah jadi. Anda membukanya di WhatsApp dan mengirimnya sendiri.">
        <p className="sample sample-message">
          Halo Toko X, kami mengingatkan tagihan {rupiah(collected)} dengan jatuh tempo 5 Jan 2027. Apakah pembayarannya bisa kami terima
          paling lambat {shortDate(collectDate, true)}? Terima kasih.
        </p>
      </Feature>
    </ul>
  )
}

function Feature({ title, text, children }: { title: string; text: string; children: ReactNode }) {
  return (
    <li className="glow reveal">
      <div>
        <h3>{title}</h3>
        <p>{text}</p>
      </div>
      <div className="samples" aria-hidden="true">
        {children}
      </div>
    </li>
  )
}

function SampleHead({ title, value }: { title: string; value: string }) {
  return (
    <p className="sample-head">
      <span>{title}</span>
      <span>{value}</span>
    </p>
  )
}
