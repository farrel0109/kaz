import type { CSSProperties } from 'react'
import { withPlan } from './demoCase'

const highest = Math.max(...withPlan.map((d) => d.cash))

/** Hiasan: satu tiang cahaya untuk setiap hari di demo, dari hari ini ke tanggal target. Tingginya bukan grafik yang akurat. */
export function Horizon() {
  return (
    <div className="horizon" aria-hidden="true">
      <div className="beams">
        {withPlan.map(({ date, cash }, i) => (
          <i key={date} style={{ '--tall': 0.55 + 0.45 * (cash / highest), '--i': i } as CSSProperties} />
        ))}
      </div>
      <div className="sweep" />
      <div className="planet" />
    </div>
  )
}
