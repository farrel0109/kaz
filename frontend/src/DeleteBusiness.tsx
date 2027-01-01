import { type FormEvent, useState } from 'react'
import type { Client } from './api'
import { Field, Slip } from './Form'
import { readForm } from './formData'
import { useSend } from './useSend'

interface Props {
  client: Client
  name: string
  onDeleted: () => void
}

export function DeleteBusiness({ client, name, onDeleted }: Props) {
  const [isAsking, setIsAsking] = useState(false)
  const { isSending, error, send } = useSend()

  function remove(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const { text } = readForm(event.currentTarget)
    void send(async () => {
      await client.deleteBusiness(text('name'))
      onDeleted()
    })
  }

  if (!isAsking)
    return (
      <div className="buttons">
        <button type="button" className="button button-reject" onClick={() => setIsAsking(true)}>
          Hapus usaha ini
        </button>
      </div>
    )
  return (
    <Slip
      title="Hapus usaha ini?"
      heading="h2"
      save="Hapus semua data"
      sending="Menghapus…"
      isDangerous
      {...{ isSending, error }}
      onSubmit={remove}
      onCancel={() => setIsAsking(false)}
    >
      <p>Semua invoice, PO, kas, target, dan rencana ikut terhapus. Kode aksesnya tidak berlaku lagi. Tidak bisa dikembalikan.</p>
      <Field label={`Ketik "${name}" untuk memastikan`}>{(id) => <input id={id} name="name" autoComplete="off" required autoFocus />}</Field>
    </Slip>
  )
}
