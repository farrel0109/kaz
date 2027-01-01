import { useCallback, useEffect, useEffectEvent, useRef, useState } from 'react'
import { ActionCard } from './ActionCard'
import { type AgentRun, type BusinessStatus, type Client, type Dashboard, messageOf, type Plan, type PlanAction, type Projection, type Records } from './api'
import { countedActions } from './cashDays'
import { CashPanel } from './CashPanel'
import { DeleteBusiness } from './DeleteBusiness'
import { ExecutePlan } from './ExecutePlan'
import { rupiah, shortDate } from './format'
import { GoalForm } from './GoalForm'
import { PastForecasts } from './PastForecasts'
import { Rail } from './Rail'
import { RecordBook } from './RecordBook'
import { RunLog } from './RunLog'

const RECHECK_POLL_MS = 1000

interface Props {
  client: Client
  onLeave: (message: string | null) => void
}

export function DashboardPage({ client, onLeave }: Props) {
  const [status, setStatus] = useState<BusinessStatus | null>(null)
  /** Kosong selama target sudah lewat dan belum ada target baru. */
  const [data, setData] = useState<Dashboard | null>(null)
  const [isEditingGoal, setIsEditingGoal] = useState(false)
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
    // Tombol yang memulai run bisa berada jauh dari log, terutama di layar kecil.
    logRef.current?.focus()
  }

  async function start() {
    setFailure(null)
    setIsRunning(true)
    try {
      follow((await client.startRun()).runId)
    } catch (reason) {
      setIsRunning(false)
      setFailure({ message: messageOf(reason), canRetry: true })
    }
  }

  async function finish(finished: AgentRun) {
    if (finished.message) setFailure({ message: finished.message, canRetry: finished.canRetry })
    if (!run?.isLive) return
    await load()
    setIsRunning(false)
    // Run otomatis tidak boleh merebut fokus, karena pemilik mungkin sedang mengisi form lain.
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
          <p role="status">Membuka catatan kas…</p>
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
  const nameLine = isDemo ? `${status.name}, data fiktif` : `${status.name}, ${shortDate(today, true)} ${status.timeZone}`

  if (!data) {
    const last = status.lastGoal
    return (
      <div className="app">
        <Rail hasGoal={false} hasActions={false} onLeave={() => onLeave(null)} />
        <main className="desk">
          <header className="top">
            <div>
              <h1 tabIndex={-1} ref={titleRef}>
                {last ? `${last.description}: target ${last.isAchieved ? 'tercapai' : 'tidak tercapai'}` : 'Tanggal target sudah lewat'}
              </h1>
              <p>{nameLine}</p>
            </div>
            {last && (
              <dl>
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
          </header>
          {error && (
            <p className="notice" role="alert">
              {error}
            </p>
          )}
          {status.isGoalWaiting && <p className="measure">Jawab dulu perkiraan di bawah. Hasil target dihitung dari kas yang benar-benar terjadi.</p>}
          {pastForecasts}
          {status.needsGoal && <GoalForm client={client} today={today} onSaved={saveGoal} />}
          {book}
          {deletion}
        </main>
      </div>
    )
  }

  const { goal } = data
  const plan = data.plans.at(0)
  // Data yang ditambah atau dibayar pemilik bisa membuat rencana lama tidak bisa dihitung lagi, atau target mustahil menjadi mungkin.
  const isOutdated = plan !== undefined && (plan.cash === null || (plan.status === 'Infeasible' && plan.cash.status === 'Enough'))
  const paidIds = new Set([...records.invoices, ...records.purchaseOrders].filter((r) => r.status === 'Paid').map((r) => r.id))
  const targetDate = shortDate(goal.targetDate, true)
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

  const hasActions = plan !== undefined && plan.actions.length > 0
  return (
    <div className="app">
      <Rail hasGoal hasActions={hasActions} onLeave={() => onLeave(null)} />

      <main className="desk">
        <header className="top">
          <div>
            <h1 tabIndex={-1} ref={titleRef}>
              {goal.description}
            </h1>
            <p>{nameLine}</p>
          </div>
          <dl>
            <div>
              <dt>Tanggal target</dt>
              <dd>{targetDate}</dd>
            </div>
            <div>
              <dt>Batas minimum kas</dt>
              <dd>{rupiah(goal.minimumCash)}</dd>
            </div>
          </dl>
          {!isDemo && !isEditingGoal && (
            <button type="button" className="button" onClick={() => setIsEditingGoal(true)}>
              Ubah target
            </button>
          )}
        </header>

        {isEditingGoal && <GoalForm client={client} today={today} goal={goal} onSaved={saveGoal} onCancel={() => setIsEditingGoal(false)} />}
        {pastForecasts}

        <CashPanel key={`${today} ${goal.targetDate}`} data={data} records={records} plan={isOutdated ? undefined : plan} {...projections} headingRef={resultRef} />

        <div className={hasActions || earlierPlans.length > 0 ? 'work has-actions' : 'work'}>
          <aside id="agen" className="panel agent" aria-labelledby="log-title">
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
              </div>
            )}
            {error && (
              <p className="notice" role="alert">
                {error}
              </p>
            )}
            {data.limitWarning && !isRunning && (
              <div className="notice" role="alert">
                <h3>Kas perlu perhatian</h3>
                <p>{data.limitWarning}</p>
              </div>
            )}
            {isOutdated && !isRunning && (
              <p className="notice" role="status">
                Data berubah sejak rencana versi {plan.version} dibuat, jadi rencana itu tidak berlaku lagi.{' '}
                {data.withoutAction.status === 'Enough'
                  ? 'Target tercapai tanpa rencana itu.'
                  : !data.isRecheckPending && !data.limitWarning && 'Susun ulang rencana.'}
              </p>
            )}
            <p className="working" role="status" hidden={!isWaiting}>
              {isDemo ? 'Data berubah. Kas dihitung ulang sebentar lagi' : 'Kas diperiksa ulang sebentar lagi'}
            </p>
            {!isOnTrack && (
              <button
                type="button"
                className={plan && !failure && !isOutdated ? 'button' : 'button button-main'}
                onClick={() => void start()}
                disabled={isRunning || failure?.canRetry === false}
              >
                {startLabel(isRunning, failure !== null, plan)}
              </button>
            )}
          </aside>

          <div className="decisions">
            {hasActions && (
              <section id="aksi" className="panel" aria-labelledby="actions-title">
                <h2 id="actions-title">Aksi di rencana versi {plan.version}</h2>
                {data.replacedNotice && !isRunning && (
                  <p className="notice" role="status">
                    {data.replacedNotice}
                  </p>
                )}
                <p className="ledger-line">
                  <span>
                    Kas {shortDate(goal.targetDate)} {plan.cashBefore === null ? 'tanpa tindakan' : 'dengan aksi yang sudah dijalankan'}
                  </span>
                  <span className={cashBefore >= goal.minimumCash ? 'amount' : 'amount is-short'}>{rupiah(cashBefore)}</span>
                </p>
                <ul className="actions">{plan.actions.map(card)}</ul>
                {plan.cash && (
                  <p className="ledger-line ledger-total">
                    <span>Jumlah kas {shortDate(goal.targetDate)}</span>
                    <span className={plan.cash.status === 'Enough' ? 'amount' : 'amount is-short'}>
                      {rupiah(plan.cash.atTarget)}
                    </span>
                  </p>
                )}
                {plan.actions.some((a) => a.isOptional) && (
                  <p className="small">Opsional: target tetap tercapai tanpa aksi itu, selama aksi lain berjalan.</p>
                )}
                {!isOutdated && (plan.status === 'Proposed' || plan.status === 'Executed') && (
                  <ExecutePlan key={plan.id} client={client} plan={plan} isLocked={isRunning} onChanged={load} />
                )}
              </section>
            )}

            {earlierPlans.map((earlier) => (
              <section key={earlier.id} className="panel" aria-labelledby={`sent-${earlier.id}`}>
                <h2 id={`sent-${earlier.id}`}>Aksi yang sudah dijalankan dari rencana versi {earlier.version}</h2>
                <ul className="actions">{earlier.actions.map(card)}</ul>
              </section>
            ))}
          </div>
        </div>

        {book}
        {deletion}
      </main>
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
