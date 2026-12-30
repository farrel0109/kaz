import type { PlanAction, RuleType } from './api'

const number = new Intl.NumberFormat('id-ID', { maximumFractionDigits: 0 })
const months = ['Jan', 'Feb', 'Mar', 'Apr', 'Mei', 'Jun', 'Jul', 'Agu', 'Sep', 'Okt', 'Nov', 'Des']

/** Tanda minus, bukan tanda hubung, supaya baris tidak terpotong di antara minus dan Rp. */
export const withMinus = (text: string) => text.replaceAll('-Rp', '\u2212Rp')

export const rupiah = (amount: number) => `${amount < 0 ? '\u2212' : ''}Rp${number.format(Math.abs(amount))}`

export const signedRupiah = (amount: number) => (amount > 0 ? `+${rupiah(amount)}` : rupiah(amount))

/** Tanggal dari server berbentuk YYYY-MM-DD dan tidak punya zona waktu, jadi tidak lewat objek Date. */
export function shortDate(iso: string, withYear = false) {
  const [year, month, day] = iso.split('-').map(Number)
  return `${day} ${months[month - 1]}${withYear ? ` ${year}` : ''}`
}

export const actionTitle = ({ type, targetName }: PlanAction) =>
  ({
    COLLECT_INVOICE: `Tagih ${targetName}`,
    POSTPONE_PO: `Tunda PO ${targetName}`,
    PARTIAL_PAY_PO: `Bayar separuh PO ${targetName}`,
  })[type]

export const actionDate = ({ type, date, promisedDate }: PlanAction) =>
  ({
    COLLECT_INVOICE: `${promisedDate ? 'Janji bayar' : 'Diperkirakan dibayar'} ${shortDate(date)}`,
    POSTPONE_PO: `Pembayaran mundur ke ${shortDate(date)}`,
    PARTIAL_PAY_PO: `Sisanya dibayar ${shortDate(date)}`,
  })[type]

export const certaintyText: Record<PlanAction['certainty'], string> = {
  Certain: 'Pasti',
  Promised: 'Dijanjikan',
  Uncertain: 'Belum pasti',
}

export const ruleText = (type: RuleType, targetName: string) =>
  ({
    NO_COLLECT: `Jangan tagih ${targetName}`,
    NO_POSTPONE: `Jangan tunda PO ${targetName}`,
    NO_PARTIAL_PAY: `Jangan bayar separuh PO ${targetName}`,
  })[type]
