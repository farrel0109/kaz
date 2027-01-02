import { useEffect, useRef, useState } from 'react'
import { prefersReducedMotion } from './motion'

const DURATION_MS = 1100

/** Angka bergerak dari nilai lama ke nilai baru setelah elemennya terlihat. */
export function useCountedCash(value: number, from = value, delay = 0) {
  const [shown, setShown] = useState(() => (prefersReducedMotion() ? value : from))
  const current = useRef(shown)
  const ref = useRef<HTMLSpanElement>(null)

  useEffect(() => {
    const start = current.current
    if (start === value || !ref.current) return
    let frame = 0
    const show = (amount: number) => {
      current.current = amount
      setShown(amount)
    }
    const observer = new IntersectionObserver(([entry]) => {
      if (!entry.isIntersecting) return
      observer.disconnect()
      const begin = performance.now() + delay
      const step = (now: number) => {
        const progress = prefersReducedMotion() ? 1 : Math.min(1, Math.max(0, (now - begin) / DURATION_MS))
        // Dibulatkan ke ribuan supaya angka yang lewat tetap mudah dibaca. Nilai akhirnya selalu tepat.
        show(progress === 1 ? value : Math.round((start + (value - start) * (1 - (1 - progress) ** 3)) / 1000) * 1000)
        if (progress < 1) frame = requestAnimationFrame(step)
      }
      frame = requestAnimationFrame(step)
    })
    // Baris nota masih tertutup animasinya sendiri, dan browser bisa menganggapnya belum terlihat. Jadi yang ditunggu kartunya.
    observer.observe(ref.current.closest('.reveal') ?? ref.current)
    return () => {
      observer.disconnect()
      cancelAnimationFrame(frame)
    }
  }, [value, delay])

  return { shown, ref }
}
