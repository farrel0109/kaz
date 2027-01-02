import { ControlSample } from './ControlSample'
import { CountedCash } from './CountedCash'
import { atTarget, openingCash, sums, targetDate, today, withoutAction } from './demoCase'
import { Features } from './Features'
import { rupiah, shortDate, signedRupiah } from './format'
import { Icon } from './Icon'

/** Angka dan nama berasal dari kasus demo, kecuali hasil survei yang sumbernya ditulis di bawahnya. Gambar contoh disembunyikan dari pembaca layar karena judul dan kalimatnya sudah menjelaskan. */
export function LandingSections() {
  return (
    <>
      <section className="band case" aria-labelledby="case-title">
        <div>
          <h2 id="case-title">Kas ada, tetapi tidak cukup sampai tanggal gajian.</h2>
          <p className="lead">Uangnya masih di pelanggan, sedangkan PO dan gaji sudah jatuh tempo. Ini kasus yang Anda buka di demo.</p>
          <p className="survey">
            Telat bayar itu umum: sembilan dari sepuluh perusahaan di Indonesia mengalaminya, dan sekitar sepertiga piutang
            antarperusahaan lewat jatuh tempo.
            <small>
              <a href="https://atradius.de/newsroom/reports/b2b-payment-practices-trends-in-indonesia-2026" target="_blank" rel="noreferrer">
                Survei Atradius, Juli 2026
              </a>
              . Tidak khusus grosir kecil.
            </small>
          </p>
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
          <p className="lead">
            Bukan sekadar pengingat tagihan. Agen mulai dari target kas Anda, lalu menimbang tagihan dan PO sekaligus.
          </p>
        </div>
        <Features />
      </section>

      <section id="cara-kerja" className="band" aria-labelledby="steps-title">
        <div className="band-head reveal">
          <h2 id="steps-title">Dari catatan sampai pesan tagihan.</h2>
          <p className="lead">Satu target dulu, misalnya gaji tanggal 25 harus terbayar.</p>
        </div>
        <ol className="journey reveal">
          {[
            ['Catat', 'Anda mengisi kas, tagihan, PO, dan target.'],
            ['Pantau', 'KaZ menghitung kas setiap hari sampai tanggal target.'],
            ['Rencanakan', 'Agen mencoba beberapa pilihan dan hanya mengajukan yang lolos hitungan.'],
            ['Putuskan', 'Anda menyetujui atau menolak setiap aksi. Jika ditolak, agen mencari jalan lain.'],
            ['Tindak lanjuti', 'Anda membuka draf pesan di WhatsApp, lalu mengirimnya sendiri.'],
            ['Sesuaikan', 'Jika pelanggan mundur atau supplier menolak, agen memeriksa ulang.'],
          ].map(([step, text]) => (
            <li key={step}>
              <h3>{step}</h3>
              <p>{text}</p>
            </li>
          ))}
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
              'Nama pelanggan dan supplier disamarkan sebelum dikirim ke AI',
              'Tanpa email atau nomor HP',
            ].map((text) => (
              <li key={text}>
                <Icon name="check" />
                {text}
              </li>
            ))}
          </ul>
        </div>
        <ControlSample />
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
            [
              'Bisakah KaZ mengikuti aturan saya?',
              'Bisa. Simpan aturannya, misalnya "jangan tagih Toko Y", dan agen mematuhinya di rencana berikutnya.',
            ],
            ['Bagaimana jika target tidak bisa tercapai?', 'KaZ mengatakannya dengan jelas, tidak memaksakan rencana.'],
            [
              'Bagaimana cara masuk lagi ke usaha saya?',
              'Dengan kode akses. Kodenya hanya tampil sekali dan tidak bisa dipulihkan, jadi simpan baik-baik.',
            ],
            ['Apakah KaZ sudah dipakai grosir sungguhan?', 'Belum. KaZ masih prototipe, jadi coba dulu dengan data demo atau nama samaran.'],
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
