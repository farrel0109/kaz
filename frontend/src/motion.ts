import { type RefObject, useEffect } from 'react'

export const prefersReducedMotion = () => window.matchMedia('(prefers-reduced-motion: reduce)').matches

/** Menyimpan letak mouse di kartu dan pembuka, supaya cahayanya bisa mengikuti. Gambarnya diatur di landing.css. */
export function usePointerLight(root: RefObject<HTMLElement | null>) {
  useEffect(() => {
    const page = root.current
    if (!page) return
    let frame = 0
    const follow = (event: PointerEvent) => {
      if (event.pointerType !== 'mouse') return
      cancelAnimationFrame(frame)
      frame = requestAnimationFrame(() => {
        const lit = (event.target as Element).closest<HTMLElement>('.glow, .answers > div, .hero, .closing')
        if (!lit) return
        const { left, top, width, height } = lit.getBoundingClientRect()
        lit.style.setProperty('--pointer-x', String((event.clientX - left) / width))
        lit.style.setProperty('--pointer-y', String((event.clientY - top) / height))
      })
    }
    page.addEventListener('pointermove', follow, { passive: true })
    return () => {
      page.removeEventListener('pointermove', follow)
      cancelAnimationFrame(frame)
    }
  }, [root])
}

/** Animasi di dalam .reveal menunggu sampai bagiannya terlihat. Jedanya diatur di index.css. */
export function useReveal(root: RefObject<HTMLElement | null>) {
  useEffect(() => {
    const observer = new IntersectionObserver(
      (entries) => {
        for (const { target, isIntersecting } of entries) {
          if (!isIntersecting) continue
          target.setAttribute('data-seen', '')
          observer.unobserve(target)
        }
      },
      { rootMargin: '0px 0px -12% 0px' },
    )
    for (const element of root.current?.querySelectorAll('.reveal') ?? []) observer.observe(element)
    return () => observer.disconnect()
  }, [root])
}
