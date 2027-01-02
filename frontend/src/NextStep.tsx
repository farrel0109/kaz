import type { Plan, PlanAction } from './api'
import { actionTitle, signedRupiah } from './format'

const stateText: Record<PlanAction['status'], string> = {
  PENDING: 'Belum diputuskan',
  APPROVED: 'Disetujui',
  REJECTED: 'Ditolak',
  EXECUTED: 'Sudah dijalankan',
  FAILED: 'Gagal dijalankan',
}

interface Props {
  /** Kosong jika belum ada rencana, rencananya tidak berlaku lagi, atau rencananya tidak perlu aksi. */
  plan: Plan | undefined
  paidIds: Set<string>
  isRunning: boolean
  isOnTrack: boolean
  /** Belum ada satu pun tagihan, PO, atau perkiraan kas. */
  isEmpty: boolean
  /** Target tercapai tanpa aksi apa pun. */
  isEnough: boolean
  failure: { message: string; canRetry: boolean } | null
  onStart: () => void
  /** Kosong di demo, karena targetnya tetap. */
  onEditGoal?: () => void
}

/** Satu hal yang perlu dilakukan pemilik sekarang. Keputusannya sendiri tetap dibuat di halaman Rencana. */
export function NextStep({ plan, paidIds, isRunning, isOnTrack, isEmpty, isEnough, failure, onStart, onEditGoal }: Props) {
  const actions = plan?.actions ?? []
  const approved = actions.filter((a) => a.status === 'APPROVED').length
  const step = nextStep()

  function nextStep(): { text: string; link?: string; href?: string } {
    if (isRunning) return { text: 'Agen sedang menyusun rencana.', link: 'Lihat langkah agen' }
    if (failure && plan?.status !== 'Proposed') return { text: failure.message, link: 'Buka rencana' }
    if (!plan) {
      if (isEmpty)
        return {
          text: 'Belum ada catatan. Tambahkan tagihan, PO, dan perkiraan kas, supaya KaZ bisa menghitung apakah kas cukup.',
          link: 'Isi catatan',
          href: '#catatan',
        }
      if (isEnough) return { text: `${enoughText} KaZ memeriksa lagi saat catatan berubah.`, link: 'Lihat kas harian', href: '#kas' }
      return { text: 'Agen membaca piutang, PO, dan aturan Anda, lalu mengusulkan aksi. Anda yang memutuskan setiap aksinya.' }
    }
    if (plan.status === 'Rejected') return { text: 'Ada aksi yang Anda tolak. Agen perlu menyusun rencana baru.', link: 'Buka rencana' }
    if (plan.status === 'Executed')
      return {
        text: isOnTrack ? 'Pesannya siap di kotak uji. Buka di WhatsApp dan kirim sendiri.' : 'Rencana sudah dijalankan, tetapi target belum tercapai.',
        link: isOnTrack ? 'Buka pesan' : 'Buka rencana',
      }
    if (actions.length === 0) return { text: '' }
    if (approved === actions.length) return { text: 'Semua aksi sudah disetujui. Rencana siap dijalankan.', link: 'Buka rencana' }
    return { text: `${approved} dari ${actions.length} aksi disetujui.`, link: 'Putuskan aksi' }
  }

  return (
    <section className="panel next-step" aria-labelledby="next-title">
      <h2 id="next-title">Langkah berikutnya</h2>
      {plan?.status === 'Infeasible' && !isRunning && !failure ? (
        <InfeasibleAdvice onEditGoal={onEditGoal} />
      ) : (
        <>
          <p>{step.text}</p>
          {/* Tombolnya di atas daftar, supaya terlihat tanpa menggulir walaupun aksinya banyak. */}
          {step.link ? (
            <a className="button button-main" href={step.href ?? '#rencana'}>
              {step.link}
            </a>
          ) : (
            <button type="button" className="button button-agent is-next" onClick={onStart}>
              Susun rencana
            </button>
          )}
        </>
      )}
      {!isRunning && actions.length > 0 && (
        <ul>
          {actions.map((action) => {
            const isPaid = paidIds.has(action.targetId)
            return (
              <li key={action.id}>
                <span>{actionTitle(action)}</span>
                <span className="amount">{signedRupiah(isPaid ? 0 : action.cashImpact)}</span>
                <span className="small">{isPaid ? 'Sudah dibayar' : stateText[action.status]}</span>
              </li>
            )
          })}
        </ul>
      )}
    </section>
  )
}

const enoughText = 'Target tercapai tanpa aksi baru, jadi belum perlu rencana.'

function InfeasibleAdvice({ onEditGoal }: Pick<Props, 'onEditGoal'>) {
  return onEditGoal ? (
    <>
      <p>
        Agen belum menemukan aksi yang membuat target tercapai. Pertimbangkan tanggal target lain, batas minimum yang lebih rendah, atau
        tambahan dana.
      </p>
      <button type="button" className="button button-main" onClick={onEditGoal}>
        Ubah target
      </button>
    </>
  ) : (
    <>
      <p>Agen belum menemukan aksi yang membuat target tercapai. Target demo tidak bisa diubah, tetapi Anda bisa mencatat tambahan dana.</p>
      <a className="button button-main" href="#catatan">
        Buka catatan
      </a>
    </>
  )
}

/** Di halaman Rencana, supaya halamannya tidak kosong saat tidak ada aksi yang perlu diputuskan. */
export function NoActions({ isInfeasible, onEditGoal }: { isInfeasible: boolean } & Pick<Props, 'onEditGoal'>) {
  return (
    <section className="panel next-step" aria-labelledby="no-actions-title">
      <h2 id="no-actions-title">{isInfeasible ? 'Target belum bisa tercapai' : 'Tidak ada aksi yang perlu diputuskan'}</h2>
      {isInfeasible ? <InfeasibleAdvice onEditGoal={onEditGoal} /> : <p>{enoughText}</p>}
    </section>
  )
}
