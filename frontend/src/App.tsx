import { useMemo, useState } from 'react'
import { createClient, createDemoSession, messageOf } from './api'
import { DashboardPage } from './DashboardPage'
import { StartPage } from './StartPage'

const TOKEN_KEY = 'kaz-demo-token'

export default function App() {
  // sessionStorage: sesi bertahan saat halaman dimuat ulang, dan hilang saat tab ditutup.
  const [token, setToken] = useState(() => sessionStorage.getItem(TOKEN_KEY))
  const [isOpening, setIsOpening] = useState(false)
  const [notice, setNotice] = useState<string | null>(null)

  function leave(message: string | null) {
    sessionStorage.removeItem(TOKEN_KEY)
    setToken(null)
    setNotice(message)
  }

  const client = useMemo(
    () => (token ? createClient(token, () => leave('Sesi demo sudah berakhir. Mulai sesi baru untuk melanjutkan.')) : null),
    [token],
  )

  async function openDemo() {
    setIsOpening(true)
    setNotice(null)
    try {
      const newToken = await createDemoSession()
      sessionStorage.setItem(TOKEN_KEY, newToken)
      setToken(newToken)
    } catch (error) {
      setNotice(messageOf(error))
    } finally {
      setIsOpening(false)
    }
  }

  return client ? (
    <DashboardPage client={client} onLeave={() => leave(null)} />
  ) : (
    <StartPage isOpening={isOpening} notice={notice} onOpen={openDemo} />
  )
}
