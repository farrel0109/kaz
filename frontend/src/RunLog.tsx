import { useEffect, useEffectEvent, useState } from 'react'
import { type AgentRun, ApiError, type Client, messageOf } from './api'
import { withMinus } from './format'
import { Icon } from './Icon'
import { prefersReducedMotion } from './motion'

const POLL_MS = 1000
const REVEAL_MS = 500
const MAX_FAILURES = 5
/** Langkah yang dicatat server saat LLM tidak menjawab, atau saat agen berhenti tanpa rencana. */
const FAILED_STEPS = ['llm_error', 'berhenti']

interface Props {
  client: Client
  runId: string
  /** False untuk run lama yang hanya dibuka lagi: langkahnya langsung ditampilkan semua. */
  isLive: boolean
  onFinished: (run: AgentRun) => void
  onLost: (message: string) => void
}

/** Log satu run. Pasang dengan key={runId}, supaya run baru mulai dari log kosong. */
export function RunLog({ client, runId, isLive, onFinished, onLost }: Props) {
  const [run, setRun] = useState<AgentRun | null>(null)
  const [shown, setShown] = useState(0)
  const reportLost = useEffectEvent(onLost)
  const reportFinished = useEffectEvent(onFinished)

  useEffect(() => {
    const abort = new AbortController()
    let timer: number | undefined
    let failures = 0
    async function poll() {
      try {
        const latest = await client.getRun(runId, abort.signal)
        failures = 0
        setRun(latest)
        if (latest.status === 'Running') timer = window.setTimeout(poll, POLL_MS)
      } catch (error) {
        if (abort.signal.aborted || (error instanceof ApiError && error.status === 401)) return
        failures += 1
        if (failures < MAX_FAILURES) timer = window.setTimeout(poll, POLL_MS * 2)
        else reportLost(messageOf(error))
      }
    }
    void poll()
    return () => {
      abort.abort()
      window.clearTimeout(timer)
    }
  }, [client, runId])

  // Beberapa langkah bisa selesai bersamaan. Ditampilkan satu per satu supaya bisa diikuti.
  const total = run?.steps.length ?? 0
  const isInstant = !isLive || prefersReducedMotion()
  const visible = isInstant ? total : Math.min(shown, total)
  useEffect(() => {
    if (isInstant || shown >= total) return
    const timer = window.setTimeout(() => setShown((n) => n + 1), shown === 0 ? 0 : REVEAL_MS)
    return () => window.clearTimeout(timer)
  }, [isInstant, shown, total])

  const isFinished = run !== null && run.status !== 'Running' && visible === total
  useEffect(() => {
    if (isFinished && run) reportFinished(run)
  }, [isFinished, run])

  return (
    <>
      <ol className="steps" role="log" aria-label="Langkah agen">
        {run?.steps.slice(0, visible).map(({ stepNo, summary, toolName }) => {
          const hasFailed = FAILED_STEPS.includes(toolName)
          return (
            <li key={stepNo} className={hasFailed ? 'has-failed' : undefined}>
              <Icon name={hasFailed ? 'alert' : 'check'} />
              <span>{withMinus(summary)}</span>
            </li>
          )
        })}
      </ol>
      {!isFinished && <p className="working">{visible === 0 ? 'Agen mulai membaca data' : 'Agen sedang bekerja'}</p>}
    </>
  )
}
