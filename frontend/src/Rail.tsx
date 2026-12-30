import { useEffect, useState } from 'react'
import { Icon, type IconName } from './Icon'

const sections: { id: string; label: string; icon: IconName }[] = [
  { id: 'kas', label: 'Kas', icon: 'cash' },
  { id: 'agen', label: 'Agen', icon: 'agent' },
  { id: 'aksi', label: 'Aksi', icon: 'actions' },
  { id: 'catatan', label: 'Catatan', icon: 'records' },
]

/** Pindah antarbagian di halaman yang sama. Bagian Aksi baru ada setelah agen menyusun rencana. */
export function Rail({ hasActions, onLeave }: { hasActions: boolean; onLeave: () => void }) {
  const [current, setCurrent] = useState('kas')

  useEffect(() => {
    const visible = new Set<string>()
    const observer = new IntersectionObserver(
      (entries) => {
        for (const { target, isIntersecting } of entries) {
          if (isIntersecting) visible.add(target.id)
          else visible.delete(target.id)
        }
        // Di layar lebar Agen dan Aksi bersebelahan, jadi pilihan yang masih terlihat dipertahankan.
        const last = [...visible].at(-1)
        setCurrent((id) => (last === undefined || visible.has(id) ? id : last))
      },
      { rootMargin: '-35% 0px -60% 0px' },
    )
    for (const { id } of sections) {
      const element = document.getElementById(id)
      if (element) observer.observe(element)
    }
    return () => observer.disconnect()
  }, [hasActions])

  return (
    <nav className="rail" aria-label="Bagian halaman">
      <p className="brand">KaZ</p>
      <ul>
        {sections
          .filter(({ id }) => id !== 'aksi' || hasActions)
          .map(({ id, label, icon }) => (
            <li key={id}>
              <a href={`#${id}`} aria-current={current === id ? 'location' : undefined} onClick={() => setCurrent(id)}>
                <Icon name={icon} />
                {label}
              </a>
            </li>
          ))}
      </ul>
      <button type="button" className="leave" onClick={onLeave}>
        <Icon name="leave" />
        Keluar
      </button>
    </nav>
  )
}
