import { rupiah } from './format'
import { useCountedCash } from './useCountedCash'

interface Props {
  value: number
  /** Angka awal di halaman awal. Di dashboard angka hanya bergerak jika hasilnya berubah. */
  from?: number
  delay?: number
}

/** Pembaca layar selalu mendapat nilai akhirnya. */
export function CountedCash({ value, from, delay }: Props) {
  const { shown, ref } = useCountedCash(value, from, delay)
  return (
    <>
      <span ref={ref} aria-hidden="true" className={shown !== value && shown < 0 ? 'is-short' : undefined}>
        {rupiah(shown)}
      </span>
      <span className="sr-only">{rupiah(value)}</span>
    </>
  )
}
