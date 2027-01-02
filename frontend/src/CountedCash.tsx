import { useEffect, useRef, useState } from 'react'
import { rupiah } from './format'
import { prefersReducedMotion } from './motion'

const DURATION_MS = 1100

interface Props {
  value: number
  /** Angka awal di halaman awal. Di dashboard angka hanya bergerak jika hasilnya berubah. */
  from?: number
  delay?: number
}

/** Angka bergerak dari nilai lama ke nilai baru setelah terlihat. Pembaca layar selalu mendapat nilai akhirnya. */
export function CountedCash({ value, from = value, delay = 0 }: Props) {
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
    observer.observe(ref.current)
    return () => {
      observer.disconnect()
      cancelAnimationFrame(frame)
    }
  }, [value, delay])

  return (
    <>
      <span ref={ref} aria-hidden="true" className={shown !== value && shown < 0 ? 'is-short' : undefined}>
        {rupiah(shown)}
      </span>
      <span className="sr-only">{rupiah(value)}</span>
    </>
  )
}
