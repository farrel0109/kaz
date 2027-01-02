import type { PageId } from './pages'

export type ActionType = 'COLLECT_INVOICE' | 'POSTPONE_PO' | 'PARTIAL_PAY_PO'
export type RuleType = 'NO_COLLECT' | 'NO_POSTPONE' | 'NO_PARTIAL_PAY'
export type RunStatus = 'Running' | 'Completed' | 'Infeasible' | 'LimitReached' | 'Failed'

export interface CashSummary {
  atTarget: number
  status: 'Enough' | 'BelowMinimum' | 'Short'
  statusText: string
  lowestAfterTarget: number
  lowestAfterTargetDate: string
  isLowestAfterTargetBelowMinimum: boolean
  warnings: string[]
}

export interface PlanAction {
  id: string
  type: ActionType
  /** Id invoice atau PO. */
  targetId: string
  targetName: string
  date: string
  cashImpact: number
  certainty: 'Certain' | 'Promised' | 'Uncertain'
  status: 'PENDING' | 'APPROVED' | 'REJECTED' | 'EXECUTED' | 'FAILED'
  reason: string
  /** Janji pelanggan yang sudah disimpan pemilik setelah aksinya dijalankan. */
  promisedDate: string | null
  isOptional: boolean
  stockDaysLeft: number | null
  /** Hanya untuk PO barang terlaris yang disentuh rencana. */
  stockWarning: string | null
  /** Draf pesan, atau yang sudah masuk kotak uji. KaZ tidak mengirimnya. */
  message: string | null
  /** Isi yang dilihat pemilik. Null jika aksi tidak bisa disetujui. */
  contentHash: string | null
  supplierAnswer: 'Agreed' | 'Refused' | null
  /** Sudah dijalankan dan masih dihitung di kas. */
  isExpected: boolean
}

export interface Plan {
  id: string
  version: number
  status: 'Proposed' | 'Rejected' | 'Infeasible' | 'Superseded' | 'Executed'
  projectedCash: number
  explanation: string
  cash: CashSummary | null
  /** Kas target dari aksi rencana sebelumnya. Null jika belum ada yang dijalankan. */
  cashBefore: number | null
  actions: PlanAction[]
  /** Melanggar aturan yang disimpan sesudahnya, jadi tidak bisa disetujui lagi. */
  breaksRule: boolean
}

export interface Dashboard {
  businessName: string
  goal: Goal
  today: string
  currentCash: number
  withoutAction: CashSummary
  plans: Plan[]
  latestRun: { id: string; status: RunStatus } | null
  /** Data baru berubah dan pemeriksaan otomatisnya belum selesai. */
  isRecheckPending: boolean
  /** Kas kurang, tetapi jatah agen habis. */
  limitWarning: string | null
  /** Rencana terbaru membatalkan persetujuan yang sudah diberikan. */
  replacedNotice: string | null
}

export type TimeZone = 'WIB' | 'WITA' | 'WIT'

export interface Goal {
  description: string
  targetDate: string
  minimumCash: number
}

/** Dibaca sebelum data lain, karena target yang sudah lewat tidak punya perhitungan kas. */
export interface BusinessStatus {
  name: string
  isDemo: boolean
  timeZone: TimeZone | null
  today: string
  /** Perkiraan kas yang tanggalnya sudah lewat dan belum dijawab. Selalu kosong di demo. */
  pastForecasts: CashEntry[]
  needsGoal: boolean
  /** Tanggal target sudah lewat, tetapi hasilnya menunggu jawaban atas pastForecasts. */
  isGoalWaiting: boolean
  lastGoal: (Goal & { finalCash: number; isAchieved: boolean }) | null
}

export interface NewBusiness {
  name: string
  timeZone: TimeZone
  currentCash: number
  goal: Goal
  usesAliases: boolean
}

export interface DailyCash {
  date: string
  cash: number
  certainCash: number
  certainAndPromisedCash: number
}

export interface Projection {
  atTarget: DailyCash
  days: DailyCash[]
}

export interface Invoice {
  id: string
  customerId: string
  customerName: string
  amount: number
  paidAmount: number
  remainingAmount: number
  dueDate: string
  promisedDate: string | null
  status: 'Open' | 'Paid'
}

export interface PurchaseOrder {
  id: string
  supplierId: string
  supplierName: string
  amount: number
  paidAmount: number
  remainingAmount: number
  /** Sisa bayar menurut jadwal terbaru, satu atau dua tanggal. Kosong jika lunas. */
  schedule: { date: string; amount: number }[]
  /** Supplier sudah menyetujui jadwal ini. */
  isScheduleAgreed: boolean
  /** Sisa stok hari ini. */
  stockDaysLeft: number
  isBestSeller: boolean
  isShipped: boolean
  /** Permintaan yang belum dijawab supplier, juga dari target sebelumnya. */
  supplierRequest: SupplierRequest | null
  status: 'Open' | 'Paid'
}

export interface SupplierRequest {
  actionId: string
  type: ActionType
  date: string
}

export interface CashEntry {
  id: string
  entryDate: string
  amount: number
  direction: 'In' | 'Out'
  category: string
  isForecast: boolean
  certainty: PlanAction['certainty']
}

export interface Records {
  invoices: Invoice[]
  purchaseOrders: PurchaseOrder[]
  cashEntries: CashEntry[]
}

/** Pelanggan atau supplier lama dikirim sebagai id, yang baru sebagai data lengkap. Tepat satu yang diisi. */
export interface NewInvoice {
  customerId: string | null
  newCustomer: { name: string; avgDaysLate: number } | null
  amount: number
  dueDate: string
}

export interface NewPurchaseOrder {
  supplierId: string | null
  newSupplier: { name: string; allowsPartialPayment: boolean } | null
  amount: number
  payDate: string
  stockDaysLeft: number
  isBestSeller: boolean
  isShipped: boolean
}

export type NewCashForecast = Omit<CashEntry, 'id' | 'isForecast'>

export interface AgentRun {
  id: string
  status: RunStatus
  message: string | null
  canRetry: boolean
  steps: { stepNo: number; summary: string; toolName: string }[]
}

export interface RuleProposal {
  ruleType: RuleType
  validUntil: string
  reason: string
  fromLlm: boolean
}

export interface ReplyProposal {
  id: string
  promisedDate: string | null
  fromLlm: boolean
}

export interface ChatAnswer {
  kind: 'Answer' | 'Summary' | 'OffTopic' | 'Introduction' | 'Direction' | 'RuleProposal'
  text: string
  /** Data yang dibaca untuk jawaban ini. */
  sources: string[]
  /** Usulan yang belum tersimpan. */
  rule: { partyId: string; partyName: string; ruleType: RuleType; validUntil: string } | null
  /** Halaman tempat tombol yang dimaksud berada. */
  page: PageId | null
  isSimulation: boolean
  remaining: number
}

export class ApiError extends Error {
  readonly status: number

  constructor(message: string, status: number) {
    super(message)
    this.status = status
  }
}

async function request<T>(path: string, token?: string, init: RequestInit = {}): Promise<T> {
  let response: Response
  try {
    response = await fetch(`/api/${path}`, {
      ...init,
      headers: {
        ...(token && { Authorization: `Bearer ${token}` }),
        ...(init.body != null && { 'Content-Type': 'application/json' }),
      },
    })
  } catch (error) {
    if (init.signal?.aborted) throw error
    throw new ApiError('Server tidak bisa dihubungi. Periksa koneksi internet, lalu coba lagi.', 0)
  }
  if (response.status === 204) return undefined as T
  if (response.ok) return response.json() as Promise<T>

  const problem = (await response.json().catch(() => null)) as { detail?: string } | null
  throw new ApiError(problem?.detail ?? `Server gagal menjawab (kode ${response.status}). Coba lagi.`, response.status)
}

const send = <T>(method: string, path: string, token?: string, body?: unknown) =>
  request<T>(path, token, { method, body: body === undefined ? undefined : JSON.stringify(body) })
const post = <T>(path: string, token?: string, body?: unknown) => send<T>('POST', path, token, body)

export const createDemoSession = () => post<{ accessToken: string }>('demo-session').then((s) => s.accessToken)

export const loginWithCode = (code: string) => post<{ accessToken: string }>('business/session', undefined, { code }).then((s) => s.accessToken)
/** Kode akses hanya ada di jawaban ini. */
export const createBusiness = (business: NewBusiness) => post<{ accessCode: string }>('business', undefined, business).then((b) => b.accessCode)
export const getBusinessOptions = (signal: AbortSignal) => request<{ isCreationOpen: boolean }>('business/options', undefined, { signal })

/** Semua panggilan untuk satu sesi. Token yang ditolak server dilaporkan lewat onExpired. */
export function createClient(token: string, onExpired: () => void) {
  const guard = async <T>(call: Promise<T>): Promise<T> => {
    try {
      return await call
    } catch (error) {
      if (error instanceof ApiError && error.status === 401) onExpired()
      throw error
    }
  }
  return {
    getStatus: async (signal?: AbortSignal) => {
      try {
        return await guard(request<BusinessStatus>('business', token, { signal }))
      } catch (error) {
        // Token masih sah, tetapi usahanya sudah dihapus, misalnya lewat tab lain.
        if (error instanceof ApiError && error.status === 404) onExpired()
        throw error
      }
    },
    setGoal: (goal: Goal) => guard(send<{ id: string }>('PUT', 'business/goal', token, goal)),
    deleteBusiness: (name: string) => guard(send<void>('DELETE', 'business', token, { name })),
    forecastHappened: (id: string, amount: number, date: string) =>
      guard(post<{ id: string }>(`cash-entries/${id}/happened`, token, { amount, date })),
    moveForecast: (id: string, date: string) => guard(send<{ id: string }>('PUT', `cash-entries/${id}/date`, token, { date })),
    removeForecast: (id: string) => guard(send<{ id: string }>('DELETE', `cash-entries/${id}`, token)),
    getDashboard: (signal?: AbortSignal) => guard(request<Dashboard>('dashboard', token, { signal })),
    getRecords: async (signal?: AbortSignal): Promise<Records> => {
      const [invoices, purchaseOrders, cashEntries] = await guard(
        Promise.all([
          request<Invoice[]>('invoices', token, { signal }),
          request<PurchaseOrder[]>('purchase-orders', token, { signal }),
          request<CashEntry[]>('cash-entries', token, { signal }),
        ]),
      )
      return { invoices, purchaseOrders, cashEntries }
    },
    getProjection: (signal?: AbortSignal) => guard(request<Projection>('cash-projection', token, { signal })),
    simulate: (actions: Pick<PlanAction, 'type' | 'targetId' | 'date'>[]) =>
      guard(post<Projection>('cash-simulation', token, { actions })),
    addInvoice: (invoice: NewInvoice) => guard(post<{ id: string }>('invoices', token, invoice)),
    addPurchaseOrder: (po: NewPurchaseOrder) => guard(post<{ id: string }>('purchase-orders', token, po)),
    addCashForecast: (entry: NewCashForecast) => guard(post<{ id: string }>('cash-entries', token, entry)),
    /** Sisa yang dilihat pemilik ikut dikirim, supaya klik kedua tidak dicatat dua kali. */
    pay: (kind: 'invoices' | 'purchase-orders', id: string, amount: number, remainingAmount: number) =>
      guard(post<{ remainingAmount: number }>(`${kind}/${id}/paid`, token, { amount, remainingAmount })),
    supplierAgreed: (actionId: string, date: string) =>
      guard(post<{ actionId: string }>(`plan-actions/${actionId}/supplier-agreed`, token, { date })),
    supplierRefused: (actionId: string) => guard(post<{ actionId: string }>(`plan-actions/${actionId}/supplier-refused`, token)),
    startRun: () => guard(post<{ runId: string }>('agent-runs', token)),
    getRun: (id: string, signal: AbortSignal) => guard(request<AgentRun>(`agent-runs/${id}`, token, { signal })),
    reject: (actionId: string, reason: string) =>
      guard(post<RuleProposal>(`plan-actions/${actionId}/reject`, token, { reason })),
    approve: (actionId: string, contentHash: string) =>
      guard(post<{ actionId: string }>(`plan-actions/${actionId}/approve`, token, { contentHash })),
    execute: (planId: string) => guard(post<{ messageCount: number }>(`plans/${planId}/execute`, token)),
    readReply: (actionId: string, text: string) => guard(post<ReplyProposal>(`plan-actions/${actionId}/reply`, token, { text })),
    confirmPromise: (messageId: string, promisedDate: string) =>
      guard(post<{ runId: string | null; message: string | null }>(`inbound-messages/${messageId}/confirm`, token, { promisedDate })),
    confirmRule: (actionId: string, rule: Omit<RuleProposal, 'fromLlm'>) =>
      guard(post<{ runId: string }>(`plan-actions/${actionId}/confirm-rule`, token, rule)),
    getChatLimits: (signal?: AbortSignal) => guard(request<{ maxLength: number; remaining: number }>('chat', token, { signal })),
    ask: (text: string) => guard(post<ChatAnswer>('chat', token, { text })),
    saveRule: (rule: { partyId: string; ruleType: RuleType; validUntil: string }) =>
      guard(post<{ message: string; runId: string | null }>('owner-rules', token, rule)),
  }
}

export type Client = ReturnType<typeof createClient>

export const messageOf = (error: unknown) =>
  error instanceof ApiError ? error.message : 'Terjadi kesalahan di halaman ini. Muat ulang, lalu coba lagi.'
