import type { DailyCash, Plan, PlanAction, Records } from './api'
import { shortDate } from './format'

export interface CashEvent {
  label: string
  amount: number
}

/**
 * Aksi yang dihitung server untuk rencana terbaru, ditambah aksi rencana lama yang sudah dijalankan.
 * Null jika tidak ada rencana yang bisa digambar, termasuk rencana Infeasible yang tidak punya aksi.
 */
export function countedActions(plans: Plan[], records: Records): PlanAction[] | null {
  const latest = plans.at(0)
  if (!latest?.cash || latest.status === 'Infeasible') return null
  const open = new Set([...records.invoices, ...records.purchaseOrders].filter((r) => r.status === 'Open').map((r) => r.id))
  const own = latest.status === 'Executed' ? [] : latest.actions.filter((a) => a.status !== 'REJECTED')
  const sent = plans.filter((p) => p.status === 'Executed').flatMap((p) => p.actions).filter((a) => a.isExpected)
  const byTarget = new Map<string, PlanAction>()
  for (const action of [...own, ...sent]) {
    if (open.has(action.targetId) && !byTarget.has(action.targetId)) byTarget.set(action.targetId, action)
  }
  return [...byTarget.values()]
}

export const realCash = ({ cashEntries }: Pick<Records, 'cashEntries'>) =>
  cashEntries.filter((e) => !e.isForecast).reduce((sum, e) => sum + (e.direction === 'In' ? e.amount : -e.amount), 0)

const REAL_CASH_LABEL = 'Kas nyata sampai hari ini'

/** Penjelasan perubahan kas per tanggal. Saldonya sendiri selalu dari server. */
export function cashEvents({ invoices, purchaseOrders, cashEntries }: Records, actions: PlanAction[], today: string) {
  const events = new Map<string, CashEvent[]>()
  const add = (date: string, label: string, amount: number) => {
    const day = date < today ? today : date
    events.set(day, [...(events.get(day) ?? []), { label, amount }])
  }

  add(today, REAL_CASH_LABEL, realCash({ cashEntries }))
  for (const entry of cashEntries) {
    if (!entry.isForecast) continue
    // Sama seperti mesin kas: kas keluar yang lewat tetap dihitung hari ini, kas masuk yang lewat menunggu jawaban pemilik.
    if (entry.entryDate >= today) add(entry.entryDate, entry.category, entry.direction === 'In' ? entry.amount : -entry.amount)
    else if (entry.direction === 'Out') add(today, `${entry.category}, belum dijawab`, -entry.amount)
  }

  const actionOn = (id: string) => actions.find((a) => a.targetId === id)
  for (const po of purchaseOrders) {
    if (po.status === 'Paid') continue
    const action = actionOn(po.id)
    if (action?.type === 'POSTPONE_PO') add(action.date, `PO ${po.supplierName} yang ditunda`, -po.remainingAmount)
    else if (action?.type === 'PARTIAL_PAY_PO') {
      // Sama seperti mesin kas: yang sudah dibayar menutup separuh pertama lebih dulu.
      const later = Math.min(po.remainingAmount, po.amount - Math.round(po.amount * 50) / 100)
      if (po.remainingAmount > later) add(po.schedule[0].date, `Separuh PO ${po.supplierName}`, later - po.remainingAmount)
      add(action.date, `Sisa PO ${po.supplierName}`, -later)
    } else for (const due of po.schedule) add(due.date, `${po.schedule.length > 1 ? 'Sebagian PO' : 'PO'} ${po.supplierName}`, -due.amount)
  }
  for (const invoice of invoices) {
    const action = actionOn(invoice.id)
    if (action && invoice.status === 'Open') add(action.date, `Tagihan ${invoice.customerName}`, invoice.remainingAmount)
  }
  return events
}

/** Arus kas sampai tanggal target per nama, dari yang terbesar. Uang masuk dan keluar dengan nama sama tidak saling mengurangi. */
export function cashFlows(events: Map<string, CashEvent[]>, targetDate: string): CashEvent[] {
  const flows = new Map<string, CashEvent>()
  for (const [date, own] of events) {
    if (date > targetDate) continue
    for (const { label, amount } of own) {
      if (label === REAL_CASH_LABEL || amount === 0) continue
      const key = `${label} ${Math.sign(amount)}`
      flows.set(key, { label, amount: amount + (flows.get(key)?.amount ?? 0) })
    }
  }
  return [...flows.values()].sort((a, b) => Math.abs(b.amount) - Math.abs(a.amount))
}

export interface CalendarCell {
  date: string
  day: number
}

/** Kolom pertama hari Senin. Sel kosong diisi null supaya tanggal jatuh di hari yang benar. */
export function monthCells(month: string): (CalendarCell | null)[] {
  const [year, number] = month.split('-').map(Number)
  const blanks = (new Date(Date.UTC(year, number - 1, 1)).getUTCDay() + 6) % 7
  const length = new Date(Date.UTC(year, number, 0)).getUTCDate()
  const days = Array.from({ length }, (_, i) => ({ date: `${month}-${String(i + 1).padStart(2, '0')}`, day: i + 1 }))
  const cells = [...Array<null>(blanks).fill(null), ...days]
  return [...cells, ...Array<null>((7 - (cells.length % 7)) % 7).fill(null)]
}

/** Batas sumbu yang dibulatkan ke kelipatan 1, 2, atau 5. */
export function cashScale(values: number[]) {
  const top = Math.max(0, ...values)
  const bottom = Math.min(0, ...values)
  const rough = (top - bottom || 1) / 4
  const power = 10 ** Math.floor(Math.log10(rough))
  const step = ([1, 2, 5].find((n) => n * power >= rough) ?? 10) * power
  const low = Math.floor(bottom / step) * step
  const high = Math.ceil(top / step) * step
  const ticks = Array.from({ length: Math.round((high - low) / step) + 1 }, (_, i) => low + i * step)
  return { low, ticks, percent: (value: number) => ((value - low) / (high - low || 1)) * 100 }
}

export function chartSummary(days: DailyCash[], targetDate: string, text: (amount: number) => string) {
  const target = days.find((d) => d.date === targetDate)
  const lowest = days.reduce((low, d) => (d.cash < low.cash ? d : low))
  return `Kas harian ${shortDate(days[0].date)} sampai ${shortDate(days[days.length - 1].date)}. ${
    target ? `Pada ${shortDate(targetDate)} ${text(target.cash)}. ` : ''
  }Terendah ${text(lowest.cash)} pada ${shortDate(lowest.date)}.`
}
