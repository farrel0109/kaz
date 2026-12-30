import { useState } from 'react'
import { messageOf } from './api'

/** Satu permintaan pada satu waktu, dengan pesan kesalahan untuk pemilik. */
export function useSend() {
  const [isSending, setIsSending] = useState(false)
  const [error, setError] = useState<string | null>(null)

  async function send(work: () => Promise<void>) {
    setIsSending(true)
    setError(null)
    try {
      await work()
    } catch (reason) {
      setError(messageOf(reason))
    } finally {
      setIsSending(false)
    }
  }

  return { isSending, error, setError, send }
}
