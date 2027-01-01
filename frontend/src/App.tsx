import { useMemo, useState } from 'react'
import { AccessCodePage } from './AccessCodePage'
import { createClient, createDemoSession, messageOf } from './api'
import { DashboardPage } from './DashboardPage'
import { StartPage } from './StartPage'

const TOKEN_KEY = 'kaz-token'

export default function App() {
  // sessionStorage: sesi bertahan saat halaman dimuat ulang, dan hilang saat tab ditutup.
  const [token, setToken] = useState(() => sessionStorage.getItem(TOKEN_KEY))
  const [newCode, setNewCode] = useState<string | null>(null)
  const [isOpening, setIsOpening] = useState(false)
  const [notice, setNotice] = useState<string | null>(null)

  function open(newToken: string) {
    sessionStorage.setItem(TOKEN_KEY, newToken)
    setToken(newToken)
    setNewCode(null)
    setNotice(null)
  }

  function leave(message: string | null) {
    sessionStorage.removeItem(TOKEN_KEY)
    setToken(null)
    setNotice(message)
  }

  const client = useMemo(
    () => (token ? createClient(token, () => leave('Sesi sudah berakhir. Mulai demo baru, atau masuk lagi dengan kode usaha Anda.')) : null),
    [token],
  )

  async function openDemo() {
    setIsOpening(true)
    setNotice(null)
    try {
      open(await createDemoSession())
    } catch (error) {
      setNotice(messageOf(error))
    } finally {
      setIsOpening(false)
    }
  }

  if (client) return <DashboardPage client={client} onLeave={leave} />
  if (newCode) return <AccessCodePage code={newCode} onOpen={open} />
  return <StartPage isOpening={isOpening} notice={notice} onOpenDemo={openDemo} onCreated={setNewCode} onLoggedIn={open} />
}
