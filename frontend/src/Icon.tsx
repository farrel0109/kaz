/** Digambar sendiri dalam satu ketebalan garis. Selalu mendampingi teks atau aria-label. */
const paths = {
  cash: 'M4 20h16M7 16v-5M12 16V5M17 16v-8',
  agent: 'M5 6h.01M5 12h.01M5 18h.01M10 6h9M10 12h9M10 18h5',
  actions: 'M4 7l2 2 3-4M4 16l2 2 3-4M13 7h7M13 16h7',
  records: 'M6 3.5h12v17l-3-2-3 2-3-2-3 2zM9.5 8.5h5M9.5 12.5h5',
  leave: 'M10 4H5v16h5M14 8l4 4-4 4M18 12H9',
  left: 'M14 7l-5 5 5 5',
  right: 'M10 7l5 5-5 5',
}

export type IconName = keyof typeof paths

export function Icon({ name }: { name: IconName }) {
  return (
    <svg className="icon" viewBox="0 0 24 24" aria-hidden="true">
      <path d={paths[name]} />
    </svg>
  )
}
