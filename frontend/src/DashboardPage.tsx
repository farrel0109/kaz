import { useCallback, useEffect, useEffectEvent, useRef, useState } from 'react'
import { ActionCard } from './ActionCard'
import { type AgentRun, type BusinessStatus, type Client, type Dashboard, messageOf, type Plan, type PlanAction, type Projection, type Records } from './api'
import { AskBox } from './AskBox'
import { cashEvents, countedActions, realCash } from './cashDays'
import { CashPanel } from './CashPanel'
import { DeleteBusiness } from './DeleteBusiness'
import { ExecutePlan } from './ExecutePlan'
import { FlowPanel } from './FlowPanel'
import { rupiah, shortDate } from './format'
import { GoalForm } from './GoalForm'
import { LeaveDialog } from './LeaveDialog'
import { NextStep, NoActions } from './NextStep'
import { type PageId, usePage } from './pages'
import { PastForecasts } from './PastForecasts'
import { Rail } from './Rail'
import { RecordBook } from './RecordBook'
import { PlanNotes, ResultPanel, ResultStrip } from './ResultPanel'
import { RunLog } from './RunLog'

const RECHECK_POLL_MS = 1000

const titles: Record<Exclude<PageId, 'ringkasan'>, string> = {
  kas: 'Kas harian',
  rencana: 'Rencana',
  catatan: 'Catatan usaha',
}

interface Props {
  client: Client
  onLeave: (message: string | null) => void
}

export function DashboardPage({ client, onLeave }: Props) {
  const [page, openPage] = usePage()
  const [status, setStatus] = useState<BusinessStatus | null>(null)
  /** Kosong selama target sudah lewat dan belum ada target baru. */
  const [data, setData] = useState<Dashboard | null>(null)
  const [isEditingGoal, setIsEditingGoal] = useState(false)
  const [isLeaving, setIsLeaving] = useState(false)
  const [records, setRecords] = useState<Records | null>(null)
  const [projections, setProjections] = useState<Projections>({ withoutAction: null, withPlan: null })
  const [error, setError] = useState<string | null>(null)
  const [run, setRun] = useState<{ id: string; isLive: boolean; isAutomatic?: boolean } | null>(null)
  const [isRunning, setIsRunning] = useState(false)
  const [failure, setFailure] = useState<{ message: string; canRetry: boolean } | null>(null)
  const resultRef = useRef<HTMLHeadingElement>(null)
  const logRef = useRef<HTMLHeadingElement>(null)
  const titleRef = useRef<HTMLHeadingElement>(null)

  const load = useCallback(
    async (signal?: AbortSignal) => {
      try {
        const nextStatus = await client.getStatus(signal)
        const isGoalOver = nextStatus.needsGoal || nextStatus.isGoalWaiting
        const [next, nextRecords] = await Promise.all([isGoalOver ? null : client.getDashboard(signal), client.getRecords(signal)])
        if (next) setProjections(await loadProjections(client, next, nextRecords, signal))
        setError(null)
        setStatus(nextStatus)
        setData(next)
        setRecords(nextRecords)
        return next
      } catch (reason) {
        if (!signal?.aborted) setError(messageOf(reason))
        return null
      }
    },
    [client],
  )

  const resume = useCallback((dashboard: Dashboard | null) => {
    if (!dashboard?.latestRun) return
    const isLive = dashboard.latestRun.status === 'Running'
    setRun({ id: dashboard.latestRun.id, isLive })
    setIsRunning(isLive)
  }, [])

  useEffect(() => {
    const abort = new AbortController()
    // oxlint-disable-next-line react/set-state-in-effect -- state baru diisi setelah server menjawab.
    void load(abort.signal).then((dashboard) => {
      if (!abort.signal.aborted) resume(dashboard)
    })
    return () => abort.abort()
  }, [load, resume])

  // Usaha nyata berganti hari sendiri, jadi halaman yang lama terbuka dimuat ulang saat dilihat lagi.
  const followsClock = status?.isDemo === false
  useEffect(() => {
    if (!followsClock) return
    const refresh = () => {
      if (document.visibilityState === 'visible') void load()
    }
    document.addEventListener('visibilitychange', refresh)
    return () => document.removeEventListener('visibilitychange', refresh)
  }, [followsClock, load])

  const adoptAutomaticRun = useEffectEvent((dashboard: Dashboard) => {
    const latest = dashboard.latestRun
    if (!latest || latest.id === run?.id) return
    const isLive = latest.status === 'Running'
    setFailure(null)
    setRun({ id: latest.id, isLive, isAutomatic: true })
    setIsRunning(isLive)
  })

  // Setelah data berubah, server menunggu sebentar lalu memutuskan sendiri apakah agen perlu berjalan.
  const isWaiting = data?.isRecheckPending === true && !isRunning
  useEffect(() => {
    if (!isWaiting) return
    const abort = new AbortController()
    let timer = window.setTimeout(poll, RECHECK_POLL_MS)
    async function poll() {
      const dashboard = await load(abort.signal)
      // Data yang dibatalkan tidak pernah sampai ke sini, karena load menjawab null.
      if (dashboard) adoptAutomaticRun(dashboard)
      if (abort.signal.aborted) return
      timer = window.setTimeout(poll, RECHECK_POLL_MS)
    }
    return () => {
      abort.abort()
      window.clearTimeout(timer)
    }
  }, [isWaiting, load])

  function follow(runId: string) {
    setFailure(null)
    setRun({ id: runId, isLive: true })
    setIsRunning(true)
    // Run bisa dimulai dari Ringkasan, atau dari kartu yang jauh di atas log di layar kecil.
    openPage('rencana')
    logRef.current?.focus()
  }

  async function start() {
    setFailure(null)
    setIsRunning(true)
    openPage('rencana')
    try {
      follow((await client.startRun()).runId)
    } catch (reason) {
      setIsRunning(false)
      setFailure({ message: messageOf(reason), canRetry: true })
    }
  }

  async function finish(finished: AgentRun) {
    // Kegagalan lama, misalnya jatah kemarin, belum tentu terulang. Setelah halaman dimuat ulang, agen boleh dicoba lagi.
    if (finished.message) setFailure({ message: finished.message, canRetry: finished.canRetry || !run?.isLive })
    if (!run?.isLive) return
    await load()
    setIsRunning(false)
    // Run otomatis tidak boleh merebut fokus, karena pemilik mungkin sedang mengisi form lain.
    // Di halaman lain hasilnya sedang tersembunyi, jadi fokus juga tidak berpindah.
    if (!finished.message && !run.isAutomatic) resultRef.current?.focus()
  }

  async function saveGoal() {
    setFailure(null)
    // Log target lama tidak berlaku untuk target yang baru dibuat.
    if (!data) setRun(null)
    await load()
    setIsEditingGoal(false)
    titleRef.current?.focus()
  }

  /** Formulirnya tepat di bawah judul, jadi fokus ke judul juga menggulir ke formulirnya. */
  function editGoal() {
    setIsEditingGoal(true)
    openPage('ringkasan')
    titleRef.current?.focus()
  }

  function cancelGoal() {
    setIsEditingGoal(false)
    titleRef.current?.focus()
  }

  async function changeRecords() {
    // Kegagalan lama belum tentu berlaku untuk data yang baru.
    setFailure(null)
    await load()
  }

  if (!status || !records || (!data && !status.needsGoal && !status.isGoalWaiting)) {
    return (
      <main className="page-state">
        {error ? (
          <>
            <h1>Halaman belum bisa dibuka</h1>
            <p role="alert">{error}</p>
            <button type="button" className="button button-main" onClick={() => void load().then(resume)}>
              Coba lagi
            </button>
          </>
        ) : (
          <>
            <h1 className="sr-only">KaZ</h1>
            <p role="status">Membuka catatan kas…</p>
          </>
        )}
      </main>
    )
  }

  const { today, isDemo } = status
  const pastForecasts = status.pastForecasts.length > 0 && (
    <PastForecasts
      client={client}
      today={today}
      forecasts={status.pastForecasts}
      onChanged={async () => {
        await changeRecords()
        titleRef.current?.focus()
      }}
    />
  )
  const shownActionIds = new Set(data?.plans.flatMap((p) => p.actions.map((a) => a.id)))
  const book = (
    <RecordBook client={client} records={records} today={today} isDemo={isDemo} shownActionIds={shownActionIds} onChanged={changeRecords} />
  )
  const deletion = !isDemo && (
    <DeleteBusiness client={client} name={status.name} onDeleted={() => onLeave('Usaha Anda dan semua datanya sudah dihapus.')} />
  )
  const owner = (
    <div className="owner">
      <span className="avatar" aria-hidden="true">
        {status.name.charAt(0).toUpperCase()}
      </span>
      <p>{status.name}</p>
      <p className="pill">{isDemo ? 'Data fiktif' : `${shortDate(today, true)} ${status.timeZone}`}</p>
    </div>
  )
  const rail = {
    unpaidInvoices: records.invoices.filter((r) => r.status === 'Open').length,
    unpaidOrders: records.purchaseOrders.filter((r) => r.status === 'Open').length,
    onLeave: () => setIsLeaving(true),
  }
  const leaveDialog = isLeaving && <LeaveDialog isDemo={isDemo} onLeave={() => onLeave(null)} onClose={() => setIsLeaving(false)} />
  const failedLoad = error && (
    <p className="notice" role="alert">
      {error}
    </p>
  )
  const bookPage = (
    <div className="page" hidden={page !== 'catatan'}>
      {book}
      {deletion}
    </div>
  )

  if (!data) {
    const last = status.lastGoal
    // Kas harian dan Rencana baru ada lagi setelah target baru dibuat.
    const isBook = page === 'catatan'
    const goalTitle = last ? `${last.description}: target ${last.isAchieved ? 'tercapai' : 'tidak tercapai'}` : 'Tanggal target sudah lewat'
    return (
      <div className="app">
        <Rail page={isBook ? page : 'ringkasan'} hasGoal={false} waiting={{ ringkasan: status.pastForecasts.length }} {...rail} />
        <main className="desk">
          <header className="top">
            <h1 tabIndex={-1} ref={titleRef}>
              {isBook ? titles.catatan : goalTitle}
            </h1>
            {owner}
          </header>
          {failedLoad}
          <div className="page" hidden={isBook}>
            {last && (
              <dl className="last-goal">
                <div>
                  <dt>Kas nyata, {shortDate(last.targetDate, true)}</dt>
                  <dd className={last.isAchieved ? undefined : 'is-short'}>{rupiah(last.finalCash)}</dd>
                </div>
                <div>
                  <dt>Batas minimum kas</dt>
                  <dd>{rupiah(last.minimumCash)}</dd>
                </div>
              </dl>
            )}
            {status.isGoalWaiting && <p className="measure">Jawab dulu perkiraan di bawah. Hasil target dihitung dari kas yang benar-benar terjadi.</p>}
            {pastForecasts}
            {status.needsGoal && <GoalForm client={client} today={today} onSaved={saveGoal} />}
          </div>
          {bookPage}
        </main>
        {leaveDialog}
      </div>
    )
  }

  const { goal } = data
  const plan = data.plans.at(0)
  // Aturan baru dari Tanya KaZ bisa melarang aksi di rencana yang sedang diajukan.
  // Data yang ditambah atau dibayar pemilik bisa membuat rencana lama tidak bisa dihitung lagi, atau target mustahil menjadi mungkin.
  const isOutdated = plan !== undefined && (plan.breaksRule || plan.cash === null || (plan.status === 'Infeasible' && plan.cash.status === 'Enough'))
  const paidIds = new Set([...records.invoices, ...records.purchaseOrders].filter((r) => r.status === 'Paid').map((r) => r.id))
  const isOnTrack = plan?.status === 'Executed' && plan.cash?.status === 'Enough'
  const cashBefore = plan?.cashBefore ?? data.withoutAction.atTarget
  const earlierPlans = data.plans.slice(1).filter((p) => p.status === 'Executed')
  const card = (action: PlanAction) => (
    <ActionCard
      key={action.id}
      client={client}
      action={action}
      today={data.today}
      isPaid={paidIds.has(action.targetId)}
      isLocked={isRunning || (isOutdated && plan.status === 'Proposed')}
      onChanged={load}
      onRunStarted={follow}
    />
  )

  // Dengan key, kabar hasil bisa pindah ke atas daftar aksi tanpa memulai ulang isinya.
  const execution = plan && !isOutdated && (plan.status === 'Proposed' || plan.status === 'Executed') && (
    <ExecutePlan key={plan.id} client={client} plan={plan} isLocked={isRunning} onChanged={load} />
  )
  const ledger = plan && (
    <div key="ledger">
      <p className="ledger-line">
        <span>
          Kas {shortDate(goal.targetDate)} {plan.cashBefore === null ? 'tanpa tindakan' : 'dengan aksi yang sudah dijalankan'}
        </span>
        <span className={cashBefore >= goal.minimumCash ? 'amount' : 'amount is-short'}>{rupiah(cashBefore)}</span>
      </p>
      {!isOutdated && plan.actions.some((a) => a.isOptional) && (
        <p className="small optional-note">Opsional: target tetap tercapai tanpa aksi itu, selama aksi lain berjalan.</p>
      )}
      <ul className="actions">{plan.actions.map(card)}</ul>
      {plan.cash && !isOutdated && (
        <p className="ledger-line ledger-total">
          <span>Jumlah kas {shortDate(goal.targetDate)}</span>
          <span className={plan.cash.status === 'Enough' ? 'amount' : 'amount is-short'}>
            {rupiah(plan.cash.atTarget)}
          </span>
        </p>
      )}
    </div>
  )

  const hasActions = plan !== undefined && plan.actions.length > 0
  const currentPlan = isOutdated ? undefined : plan
  const isInfeasible = currentPlan?.status === 'Infeasible'
  const isEnough = (currentPlan?.cash ?? data.withoutAction).status === 'Enough'
  const isEmpty = records.invoices.length + records.purchaseOrders.length === 0 && !records.cashEntries.some((e) => e.isForecast)
  const waitingActions = currentPlan?.status === 'Proposed' ? currentPlan.actions.filter((a) => a.status === 'PENDING').length : 0
  const planned = currentPlan ? projections.withPlan : null
  const shown = planned ?? projections.withoutAction
  const events = cashEvents(records, planned ? (countedActions(data.plans, records) ?? []) : [], today)
  const cashPanel = (
    <CashPanel
      key={`${today} ${goal.targetDate}`}
      data={data}
      plan={currentPlan}
      shown={shown}
      baseline={planned && projections.withoutAction}
      isPlanned={planned !== null}
      events={events}
      realCash={realCash(records)}
    />
  )
  const agentPanel = (
    <aside className="panel agent" aria-labelledby="log-title">
      <h2 id="log-title" tabIndex={-1} ref={logRef}>
        Langkah agen
      </h2>
      {!run && !isRunning && <p>Agen membaca piutang, PO, dan aturan Anda, lalu mencoba beberapa cara. Langkahnya muncul di sini.</p>}
      {run && (
        <RunLog
          key={run.id}
          client={client}
          runId={run.id}
          isLive={run.isLive}
          onFinished={(finished) => void finish(finished)}
          onLost={(message) => {
            setIsRunning(false)
            setFailure({ message, canRetry: true })
          }}
        />
      )}
      {failure && !isRunning && (
        <div className="notice" role="alert">
          <h3>Rencana belum jadi</h3>
          <p>{failure.message}</p>
          {!failure.canRetry && <p>Mencoba lagi sekarang akan gagal dengan sebab yang sama. Muat ulang halaman ini nanti, lalu coba lagi.</p>}
        </div>
      )}
      <p className="working" role="status" hidden={!isWaiting}>
        {isDemo ? 'Data berubah. Kas dihitung ulang sebentar lagi' : 'Kas diperiksa ulang sebentar lagi'}
      </p>
      {!isOnTrack && (
        <button
          type="button"
          className={`button button-agent ${isRunning ? 'is-working' : plan && !failure && !isOutdated ? '' : 'is-next'}`}
          onClick={() => void start()}
          disabled={isRunning || failure?.canRetry === false}
        >
          {startLabel(isRunning, failure !== null, plan)}
        </button>
      )}
    </aside>
  )

  return (
    <div className="app">
      <Rail page={page} hasGoal waiting={{ ringkasan: status.pastForecasts.length, rencana: waitingActions }} {...rail} />

      <main className="desk">
        <header className={page === 'ringkasan' ? 'top' : 'top is-compact'}>
          <div>
            <h1 tabIndex={-1} ref={titleRef}>
              {page === 'ringkasan' ? goal.description : titles[page]}
            </h1>
            <div className="buttons">
              <p>
                Target {shortDate(goal.targetDate, true)}, batas minimum kas {rupiah(goal.minimumCash)}
              </p>
              {!isDemo && !isEditingGoal && page === 'ringkasan' && (
                <button type="button" className="button button-plain" onClick={editGoal}>
                  Ubah target
                </button>
              )}
            </div>
          </div>
          {owner}
        </header>

        {/* Di Kas harian, angkanya harus sama dengan grafik, yang tidak digambar untuk kas terbaik dari target mustahil. */}
        {page !== 'ringkasan' && <ResultStrip data={data} plan={page === 'kas' && !planned ? undefined : currentPlan} headingRef={resultRef} />}
        {failedLoad}
        {data.limitWarning && !isRunning && (
          <div className="notice" role="alert">
            <h2>Kas perlu perhatian</h2>
            <p>{data.limitWarning}</p>
          </div>
        )}
        {isOutdated && !isRunning && (
          <p className="notice" role="status">
            {plan.breaksRule
              ? `Rencana versi ${plan.version} melanggar aturan yang Anda simpan, jadi tidak bisa disetujui lagi.`
              : `Data berubah sejak rencana versi ${plan.version} dibuat, jadi rencana itu tidak berlaku lagi.`}{' '}
            {data.withoutAction.status === 'Enough'
              ? 'Target tercapai tanpa rencana itu.'
              : !data.isRecheckPending && !data.limitWarning && 'Susun ulang rencana.'}
          </p>
        )}

        {/* Halaman yang tidak dipilih hanya disembunyikan, supaya isian form dan log agen tidak hilang saat pindah. */}
        <div className="page" hidden={page !== 'ringkasan'}>
          {isEditingGoal && <GoalForm client={client} today={today} goal={goal} onSaved={saveGoal} onCancel={cancelGoal} />}
          <ResultPanel data={data} plan={currentPlan} shown={shown} />
          {pastForecasts}
          <div className="summary">
            <NextStep
              plan={hasActions || isInfeasible ? currentPlan : undefined}
              paidIds={paidIds}
              isRunning={isRunning}
              isOnTrack={isOnTrack}
              isEmpty={isEmpty}
              isEnough={isEnough}
              failure={failure}
              onStart={() => void start()}
              onEditGoal={isDemo ? undefined : editGoal}
            />
            <PlanNotes plan={currentPlan} />
            <FlowPanel events={events} today={today} targetDate={goal.targetDate} version={planned ? plan?.version : undefined} />
          </div>
          <AskBox
            client={client}
            records={records}
            today={today}
            isDemo={isDemo}
            isRunning={isRunning}
            onChanged={changeRecords}
            onRunStarted={follow}
            onOpenPage={openPage}
          />
        </div>

        <div className="page" hidden={page !== 'kas'}>
          {cashPanel}
        </div>

        <div className="page" hidden={page !== 'rencana'}>
          <PlanNotes plan={currentPlan} />
          <div className={hasActions || isInfeasible || (isEnough && !isEmpty) || earlierPlans.length > 0 ? 'work has-actions' : 'work'}>
            <div className="decisions">
              {!hasActions && !isRunning && !failure && !isOutdated && (isInfeasible || (isEnough && !isEmpty)) && (
                <NoActions isInfeasible={isInfeasible} onEditGoal={isDemo ? undefined : editGoal} />
              )}
              {hasActions && (
                <section className="panel" aria-labelledby="actions-title">
                  <h2 id="actions-title">Aksi di rencana versi {plan.version}</h2>
                  {data.replacedNotice && !isRunning && (
                    <p className="notice" role="status">
                      {data.replacedNotice}
                    </p>
                  )}
                  {plan.status === 'Rejected' && !isRunning && (
                    <div className="notice">
                      <p role="status">
                        Ada aksi yang Anda tolak, jadi rencana ini tidak bisa dijalankan dan aksi lainnya tidak perlu disetujui.
                        {failure?.canRetry !== false && ' Agen bisa mencari jalan lain.'}
                      </p>
                      {failure?.canRetry !== false && (
                        <button type="button" className="button" onClick={() => void start()}>
                          Susun rencana baru
                        </button>
                      )}
                    </div>
                  )}
                  {plan.status === 'Executed' ? [execution, ledger] : [ledger, execution]}
                </section>
              )}
              {earlierPlans.map((earlier) => (
                <section key={earlier.id} className="panel" aria-labelledby={`sent-${earlier.id}`}>
                  <h2 id={`sent-${earlier.id}`}>Aksi yang sudah dijalankan dari rencana versi {earlier.version}</h2>
                  <ul className="actions">{earlier.actions.map(card)}</ul>
                </section>
              ))}
            </div>
            {agentPanel}
          </div>
        </div>

        {bookPage}
      </main>
      {leaveDialog}
    </div>
  )
}

interface Projections {
  withoutAction: Projection | null
  withPlan: Projection | null
}

/** Grafik hanya pelengkap. Jika gagal dimuat, angka dan keputusan di halaman tetap bisa dipakai. */
async function loadProjections(client: Client, dashboard: Dashboard, records: Records, signal?: AbortSignal): Promise<Projections> {
  const actions = countedActions(dashboard.plans, records)
  const [withoutAction, withPlan] = await Promise.all([
    client.getProjection(signal).catch(() => null),
    actions && client.simulate(actions.map(({ type, targetId, date }) => ({ type, targetId, date }))).catch(() => null),
  ])
  // Batang rencana tidak digambar jika hasilnya berbeda dari angka rencana yang dihitung server.
  const matches = withPlan?.atTarget.cash === dashboard.plans.at(0)?.cash?.atTarget
  return { withoutAction, withPlan: matches ? withPlan : null }
}

function startLabel(isRunning: boolean, hasFailed: boolean, plan: Plan | undefined) {
  if (isRunning) return 'Agen sedang bekerja…'
  if (hasFailed) return 'Coba lagi'
  if (!plan) return 'Susun rencana'
  if (plan.status === 'Executed') return 'Susun rencana lanjutan'
  return plan.status === 'Rejected' ? 'Susun rencana baru' : 'Susun ulang rencana'
}
