import type { DailyCash } from './api'

/** Kasus acuan di docs/rancangan.md, sama dengan data yang dibuat untuk sesi demo. Hanya dipakai di halaman awal. */
export const openingCash = 20_000_000
export const today = '2027-01-10'
export const targetDate = '2027-01-25'

interface Flow {
  label: string
  day: number
  amount: number
  /** Uang masuk yang belum pasti tidak dihitung sebagai kas pasti. */
  isUncertain?: boolean
}

const flows: Flow[] = [
  { label: 'Pemasukan', day: 18, amount: 8_000_000, isUncertain: true },
  { label: 'Operasional', day: 15, amount: -4_000_000 },
  { label: 'PO ke dua supplier', day: 20, amount: -12_000_000 },
  { label: 'PO ke dua supplier', day: 22, amount: -6_000_000 },
  { label: 'Gaji', day: 25, amount: -18_000_000 },
]

/** Rencana contoh: Toko X ditagih, dan PO Supplier B mundur ke setelah tanggal target. */
export const collected = 7_000_000
export const postponed = 6_000_000
const plannedFlows: Flow[] = [
  ...flows,
  { label: 'Tagihan Toko X', day: 20, amount: collected, isUncertain: true },
  { label: 'PO Supplier B ditunda', day: 22, amount: postponed, isUncertain: true },
]

const sum = (own: Flow[]) => own.reduce((total, { amount }) => total + amount, 0)

function dailyCash(own: Flow[]): DailyCash[] {
  const first = Number(today.slice(-2))
  return Array.from({ length: Number(targetDate.slice(-2)) - first + 1 }, (_, i) => {
    const past = own.filter(({ day }) => day <= first + i)
    const certainCash = openingCash + sum(past.filter((f) => !f.isUncertain))
    return { date: `2027-01-${first + i}`, cash: openingCash + sum(past), certainCash, certainAndPromisedCash: certainCash }
  })
}

export const withoutAction = dailyCash(flows)
export const withPlan = dailyCash(plannedFlows)
export const atTarget = (days: DailyCash[]) => days[days.length - 1]

export const sums = [...new Set(flows.map((f) => f.label))].map((label) => ({
  label,
  amount: sum(flows.filter((f) => f.label === label)),
}))
