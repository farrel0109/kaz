import { useState } from 'react'
import { CountedCash } from './CountedCash'
import { atTarget, collected, targetDate, withPlan } from './demoCase'
import { shortDate, signedRupiah } from './format'

const approved = atTarget(withPlan).cash
const target = shortDate(targetDate)

const results = {
  none: { cash: approved, text: 'Silakan dicoba. Ini contoh, jadi tidak ada yang dikirim atau disimpan.' },
  yes: { cash: approved, text: 'Disetujui. Rencana baru bisa dijalankan setelah semua aksinya disetujui.' },
  no: { cash: approved - collected, text: `Ditolak. Kas ${target} menjadi kurang, jadi agen mencari jalan lain.` },
}

/** Kartu aksi yang bisa dicoba tanpa membuka demo. Keputusannya hanya ada di halaman ini. */
export function ControlSample() {
  const [decision, setDecision] = useState<keyof typeof results>('none')
  const { cash, text } = results[decision]
  // Ditekan sekali lagi berarti keputusannya dibatalkan.
  const decide = (choice: 'yes' | 'no') => setDecision(decision === choice ? 'none' : choice)

  return (
    <div className={`glow glow-corners reveal control-${decision}`} role="group" aria-label="Contoh keputusan: tagih Toko X">
      <div className="sample">
        <p className="sample-head">
          <span>Tagih Toko X</span>
          <span>{signedRupiah(collected)}</span>
        </p>
        <p className="tag tag-uncertain">Belum pasti</p>
        <p>Tagihan terbesar yang belum dibayar. Tanpa aksi ini, rencana tidak mencapai target.</p>
        <div className="sample-buttons">
          <button type="button" className="button button-reject" aria-pressed={decision === 'no'} onClick={() => decide('no')}>
            Tolak
          </button>
          <button type="button" className="button button-main" aria-pressed={decision === 'yes'} onClick={() => decide('yes')}>
            Setuju
          </button>
        </div>
        <div className="sample-result">
          <p className="sample-head">
            <span>Kas {target} dengan rencana</span>
            <span className={cash < 0 ? 'is-short' : undefined}>
              <CountedCash value={cash} />
            </span>
          </p>
          <p role="status">{text}</p>
        </div>
      </div>
    </div>
  )
}
