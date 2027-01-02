import { useCallback, useEffect, useState } from 'react'
import { flushSync } from 'react-dom'

export type PageId = 'ringkasan' | 'kas' | 'rencana' | 'catatan'

const ids: PageId[] = ['ringkasan', 'kas', 'rencana', 'catatan']

const readPage = () => ids.find((id) => `#${id}` === window.location.hash) ?? 'ringkasan'
const scrollToTop = () => window.scrollTo({ top: 0, behavior: 'instant' })

/** Halaman dashboard mengikuti alamat (#rencana), jadi tombol kembali dan muat ulang tetap bekerja. */
export function usePage() {
  const [page, setPage] = useState(readPage)

  useEffect(() => {
    const follow = () => {
      setPage(readPage())
      scrollToTop()
    }
    window.addEventListener('hashchange', follow)
    return () => window.removeEventListener('hashchange', follow)
  }, [])

  /** Halamannya sudah tampil saat fungsi ini selesai, jadi fokus keyboard bisa langsung dipindahkan ke isinya. */
  const open = useCallback((next: PageId) => {
    if (next === readPage()) return
    window.history.pushState(null, '', `#${next}`)
    flushSync(() => setPage(next))
    scrollToTop()
  }, [])

  return [page, open] as const
}
