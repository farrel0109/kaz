import { type RefObject, useEffect } from 'react'

export const prefersReducedMotion = () => window.matchMedia('(prefers-reduced-motion: reduce)').matches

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
