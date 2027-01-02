import type { ReactNode } from 'react'
import { atTarget, collectDate, collected, openingCash, postponedDate, sums, targetDate, today, withoutAction } from './demoCase'
import { DemoChart } from './DemoPreview'
import { CountedCash } from './CountedCash'
import { rupiah, shortDate, signedRupiah } from './format'
import { Icon } from './Icon'

/** Semua angka dan nama berasal dari kasus demo. Gambar contoh disembunyikan dari pembaca layar karena judul dan kalimatnya sudah menjelaskan. */
export function LandingSections() {
  return (
    <>
      <section className="band case" aria-labelledby="case-title">
        <div>
          <h2 id="case-title">Kas ada, tetapi tidak cukup sampai tanggal gajian.</h2>
          <p className="lead">Uangnya masih di pelanggan, sedangkan PO dan gaji sudah jatuh tempo. Ini kasus yang Anda buka di demo.</p>
        </div>
        <dl className="sums glow reveal">
          <div>
            <dt>Kas hari ini, {shortDate(today)}</dt>
            <dd>{rupiah(openingCash)}</dd>
          </div>
          {sums.map(({ label, amount }) => (
            <div key={label}>
              <dt>{label}</dt>
              <dd>{signedRupiah(amount)}</dd>
            </div>
          ))}
          <div className="sums-total">
            <dt>Jumlah kas {shortDate(targetDate)}</dt>
            <dd className="is-short">
              <CountedCash value={atTarget(withoutAction).cash} from={openingCash} delay={900} />
            </dd>
          </div>
        </dl>
      </section>

      <section className="band" aria-labelledby="work-title">
        <div className="band-head reveal">
          <h2 id="work-title">KaZ mencari jalan, Anda memilih.</h2>
          <p className="lead">Agen memeriksa catatan Anda lalu mengajukan aksi yang membuat kas cukup.</p>
        </div>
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
            <DemoChart />
          </li>
          <Feature title="Memilih tagihan" text="Agen menjelaskan alasannya untuk setiap tagihan yang diusulkan.">
            <div className="sample">
              <SampleHead title="Tagih Toko X" value={signedRupiah(collected)} />
              <p className="tag tag-uncertain">Belum pasti</p>
              <p>Tagihan terbesar yang belum dibayar. Diperkirakan dibayar {shortDate(collectDate)}.</p>
            </div>
          </Feature>
          <Feature title="Menjaga stok" text="PO barang terlaris tidak ditunda sembarangan, supaya toko tidak kehabisan stok.">
            <div className="sample">
              <SampleHead title="PO Supplier A" value="Tetap dibayar" />
              <p>Barang terlaris, sisa stok 5 hari.</p>
            </div>
            <div className="sample">
              <SampleHead title="PO Supplier B" value={`Ditunda ke ${shortDate(postponedDate)}`} />
              <p>Sisa stok 45 hari.</p>
            </div>
          </Feature>
          <Feature title="Menyiapkan pesan" text="Draf pesannya sudah jadi. Anda membukanya di WhatsApp dan mengirimnya sendiri.">
            <p className="sample sample-message">
              Halo Toko X, kami mengingatkan tagihan {rupiah(collected)} dengan jatuh tempo 5 Jan 2027. Apakah pembayarannya bisa kami
              terima paling lambat {shortDate(collectDate, true)}? Terima kasih.
            </p>
          </Feature>
        </ul>
      </section>

      <section id="cara-kerja" className="band" aria-labelledby="steps-title">
        <div className="band-head reveal">
          <h2 id="steps-title">Tiga langkah sampai rencana siap.</h2>
          <p className="lead">Satu target dulu, misalnya gaji tanggal 25 harus terbayar.</p>
        </div>
        <ol className="three reveal">
          <li>
            <h3>Catat kas, tagihan, dan PO</h3>
            <p>Tulis juga target Anda dan tanggalnya.</p>
          </li>
          <li>
            <h3>Agen menyusun rencana</h3>
            <p>Agen mencoba beberapa pilihan dan hanya mengajukan yang lolos hitungan.</p>
          </li>
          <li>
            <h3>Anda yang memutuskan</h3>
            <p>Setujui atau tolak setiap aksi. Jika ditolak, agen mencari jalan lain.</p>
          </li>
        </ol>
      </section>

      <section id="kendali" className="band case" aria-labelledby="control-title">
        <div>
          <h2 id="control-title">Tidak ada yang berjalan tanpa persetujuan Anda.</h2>
          <ul className="checks reveal">
            {[
              'Setiap aksi disetujui sendiri-sendiri',
              'KaZ tidak mengirim pesan apa pun',
              'Kas pasti, dijanjikan, dan belum pasti selalu dibedakan',
              'Tanpa email atau nomor HP',
            ].map((text) => (
              <li key={text}>
                <Icon name="check" />
                {text}
              </li>
            ))}
          </ul>
        </div>
        <div className="glow glow-corners reveal" aria-hidden="true">
          <div className="sample">
            <SampleHead title="Tagih Toko X" value={signedRupiah(collected)} />
            <p className="tag tag-uncertain">Belum pasti</p>
            <p>Tagihan terbesar yang belum dibayar. Tanpa aksi ini, rencana tidak mencapai target.</p>
            <div className="sample-buttons">
              <span className="is-short">Tolak</span>
              <span>Setuju</span>
            </div>
          </div>
        </div>
      </section>

      <section id="tanya-jawab" className="band" aria-labelledby="faq-title">
        <div className="band-head reveal">
          <h2 id="faq-title">Yang sering perlu dipastikan</h2>
          <p className="lead">Jawaban singkat sebelum Anda mencoba.</p>
        </div>
        <div className="answers reveal">
          {[
            ['Apakah KaZ mengirim pesan ke pelanggan?', 'Tidak. KaZ hanya menyiapkan drafnya. Anda yang mengirim lewat WhatsApp.'],
            ['Siapa yang menghitung kasnya?', 'Program, bukan AI. Agen mengusulkan aksi, lalu program menghitung hasilnya.'],
            ['Bagaimana jika target tidak bisa tercapai?', 'KaZ mengatakannya dengan jelas, tidak memaksakan rencana.'],
            [
              'Bagaimana cara masuk lagi ke usaha saya?',
              'Dengan kode akses. Kodenya hanya tampil sekali dan tidak bisa dipulihkan, jadi simpan baik-baik.',
            ],
          ].map(([question, answer]) => (
            <div key={question}>
              <h3>{question}</h3>
              <p>{answer}</p>
            </div>
          ))}
        </div>
      </section>
    </>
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
