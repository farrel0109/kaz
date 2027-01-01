import type { PlanAction, RuleType } from './api'

const number = new Intl.NumberFormat('id-ID', { maximumFractionDigits: 0 })
const months = ['Jan', 'Feb', 'Mar', 'Apr', 'Mei', 'Jun', 'Jul', 'Agu', 'Sep', 'Okt', 'Nov', 'Des']

/** Tanda minus, bukan tanda hubung, supaya baris tidak terpotong di antara minus dan Rp. */
export const withMinus = (text: string) => text.replaceAll('-Rp', '\u2212Rp')

export const rupiah = (amount: number) => `${amount < 0 ? '\u2212' : ''}Rp${number.format(Math.abs(amount))}`

/** Untuk sumbu dan balon grafik: 12 jt, 1,5 M. Nilai lengkapnya selalu ada di rincian hari. */
export function compactRupiah(amount: number) {
  const [unit, name] = Math.abs(amount) >= 1e9 ? [1e9, ' M'] : Math.abs(amount) >= 1e6 ? [1e6, ' jt'] : Math.abs(amount) >= 1e3 ? [1e3, ' rb'] : [1, '']
  const text = new Intl.NumberFormat('id-ID', { maximumFractionDigits: 1 }).format(Math.abs(amount) / unit)
  return `${amount < 0 ? '\u2212' : ''}${text}${name}`
}

export const signedRupiah = (amount: number) => (amount > 0 ? `+${rupiah(amount)}` : rupiah(amount))

/** Hanya angka bulat, dengan atau tanpa titik ribuan. "7.5" ditolak, supaya tidak dibaca sebagai 75. */
export function parseRupiah(text: string) {
  const clean = text.replace(/^\s*rp/i, '').trim()
  return /^(\d+|\d{1,3}(\.\d{3})+)$/.test(clean) ? Number(clean.replaceAll('.', '')) : null
}

export const plainNumber = (amount: number) => number.format(amount)

/** Tanpa nomor, jadi pemilik memilih sendiri penerimanya di WhatsApp. */
export const whatsAppLink = (message: string) => `https://wa.me/?text=${encodeURIComponent(message)}`

/** Tanggal dari server berbentuk YYYY-MM-DD dan tidak punya zona waktu, jadi tidak lewat objek Date. */
export function shortDate(iso: string, withYear = false) {
  const [year, month, day] = iso.split('-').map(Number)
  return `${day} ${months[month - 1]}${withYear ? ` ${year}` : ''}`
}

const longMonths = ['Januari', 'Februari', 'Maret', 'April', 'Mei', 'Juni', 'Juli', 'Agustus', 'September', 'Oktober', 'November', 'Desember']

/** Dari YYYY-MM. */
export function monthTitle(month: string) {
  const [year, number] = month.split('-').map(Number)
  return `${longMonths[number - 1]} ${year}`
}

export const actionTitle = ({ type, targetName }: PlanAction) =>
  ({
    COLLECT_INVOICE: `Tagih ${targetName}`,
    POSTPONE_PO: `Tunda PO ${targetName}`,
    PARTIAL_PAY_PO: `Bayar separuh PO ${targetName}`,
  })[type]

export const actionDate = ({ type, date, promisedDate, supplierAnswer }: PlanAction) =>
  ({
    COLLECT_INVOICE: `${promisedDate ? 'Janji bayar' : 'Diperkirakan dibayar'} ${shortDate(date)}`,
    POSTPONE_PO: `${supplierAnswer === 'Refused' ? 'Diminta mundur' : 'Pembayaran mundur'} ke ${shortDate(date)}`,
    PARTIAL_PAY_PO: `${supplierAnswer === 'Refused' ? 'Diminta sisanya' : 'Sisanya'} dibayar ${shortDate(date)}`,
  })[type]

export const certaintyText: Record<PlanAction['certainty'], string> = {
  Certain: 'Pasti',
  Promised: 'Dijanjikan',
  Uncertain: 'Belum pasti',
}

/** Seberapa pasti aksinya, atau kabar terakhir setelah aksinya dijalankan. */
export function actionState({ status, certainty, supplierAnswer, isExpected }: PlanAction) {
  if (supplierAnswer) return supplierAnswer === 'Agreed' ? 'Disepakati supplier' : 'Ditolak supplier'
  return status === 'EXECUTED' && !isExpected ? 'Tidak dihitung lagi' : certaintyText[certainty]
}

export const ruleText = (type: RuleType, targetName: string) =>
  ({
    NO_COLLECT: `Jangan tagih ${targetName}`,
    NO_POSTPONE: `Jangan tunda PO ${targetName}`,
    NO_PARTIAL_PAY: `Jangan bayar separuh PO ${targetName}`,
  })[type]
