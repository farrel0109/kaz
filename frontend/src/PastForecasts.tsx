import { type FormEvent, useId, useState } from 'react'
import type { CashEntry, Client } from './api'
import { Amount, Field } from './Form'
import { BAD_AMOUNT, readForm } from './formData'
import { parseRupiah, shortDate, signedRupiah } from './format'
import { useSend } from './useSend'

interface Props {
  client: Client
  today: string
  forecasts: CashEntry[]
  onChanged: () => Promise<unknown>
}

/** Perkiraan yang tanggalnya sudah lewat tidak hilang diam-diam. Pemilik menjawabnya satu per satu. */
export function PastForecasts({ forecasts, ...shared }: Props) {
  return (
    <section className="panel past" aria-labelledby="past-title">
      <h2 id="past-title">Sudah terjadi?</h2>
      <p className="measure">
        Tanggal {forecasts.length === 1 ? 'perkiraan kas ini' : `${forecasts.length} perkiraan kas ini`} sudah lewat. Sebelum Anda jawab, kas
        keluar tetap dihitung hari ini, dan kas masuk belum dihitung.
      </p>
      <ul>
        {forecasts.map((forecast) => (
          <Forecast key={forecast.id} forecast={forecast} {...shared} />
        ))}
      </ul>
    </section>
  )
}

type Answer = 'happened' | 'move' | 'remove'

const answers: { answer: Answer; label: string }[] = [
  { answer: 'happened', label: 'Sudah terjadi' },
  { answer: 'move', label: 'Pindahkan tanggal' },
  { answer: 'remove', label: 'Hapus' },
]

function Forecast({ forecast, client, today, onChanged }: Omit<Props, 'forecasts'> & { forecast: CashEntry }) {
  const id = useId()
  const [answer, setAnswer] = useState<Answer | null>(null)
  const { isSending, error, setError, send } = useSend()
  const isIncome = forecast.direction === 'In'

  function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const { text } = readForm(event.currentTarget)
    const amount = answer === 'happened' ? parseRupiah(text('amount')) : 0
    if (amount === null) return setError(BAD_AMOUNT)
    void send(async () => {
      if (answer === 'happened') await client.forecastHappened(forecast.id, amount, text('date'))
      else if (answer === 'move') await client.moveForecast(forecast.id, text('date'))
      else await client.removeForecast(forecast.id)
      await onChanged()
    })
  }

  return (
    <li className="action">
      <div className="action-head">
        <h3 id={`${id}-name`}>{forecast.category}</h3>
        <p className="amount">{signedRupiah(isIncome ? forecast.amount : -forecast.amount)}</p>
      </div>
      <p className="small">
        Perkiraan kas {isIncome ? 'masuk' : 'keluar'} {shortDate(forecast.entryDate, true)}
      </p>
      {answer === null ? (
        <div className="buttons">
          {answers.map((option) => (
            <button
              key={option.answer}
              type="button"
              className={option.answer === 'remove' ? 'button button-plain' : 'button'}
              aria-describedby={`${id}-name`}
              onClick={() => setAnswer(option.answer)}
            >
              {option.label}
            </button>
          ))}
        </div>
      ) : (
        <form className="slip" onSubmit={save} aria-labelledby={`${id}-question`}>
          <h4 id={`${id}-question`} tabIndex={-1} ref={focusOnMount}>
            {answer === 'happened' && 'Berapa dan kapan sebenarnya?'}
            {answer === 'move' && 'Pindahkan ke tanggal berapa?'}
            {answer === 'remove' && 'Hapus perkiraan ini?'}
          </h4>
          {answer === 'remove' ? (
            <p>Pilih ini jika uangnya tidak jadi {isIncome ? 'masuk' : 'keluar'}. Tidak bisa dibatalkan.</p>
          ) : (
            <div className="fields">
              {answer === 'happened' && <Amount initial={forecast.amount} />}
              <Field label={answer === 'happened' ? `Tanggal uang ${isIncome ? 'masuk' : 'keluar'}` : 'Tanggal baru'}>
                {(fieldId) => (
                  <input
                    id={fieldId}
                    name="date"
                    type="date"
                    required
                    {...(answer === 'happened' ? { max: today, defaultValue: forecast.entryDate } : { min: today, defaultValue: today })}
                  />
                )}
              </Field>
            </div>
          )}
          <p className="notice" role="alert" hidden={!error}>
            {error}
          </p>
          <div className="buttons">
            <button type="submit" className={answer === 'remove' ? 'button button-reject' : 'button button-main'} disabled={isSending}>
              {isSending ? 'Menyimpan…' : { happened: 'Catat sebagai kas nyata', move: 'Simpan tanggal', remove: 'Hapus perkiraan' }[answer]}
            </button>
            <button
              type="button"
              className="button button-plain"
              disabled={isSending}
              onClick={() => {
                setError(null)
                setAnswer(null)
              }}
            >
              Batal
            </button>
          </div>
        </form>
      )}
    </li>
  )
}

const focusOnMount = (element: HTMLElement | null) => element?.focus()
