export const BAD_AMOUNT = 'Tulis nominal dalam rupiah tanpa koma, misalnya 7.000.000.'
export const NAME_LENGTH = 60

export function readForm(form: HTMLFormElement) {
  const data = new FormData(form)
  const text = (name: string) => String(data.get(name) ?? '').trim()
  return { text, whole: (name: string) => Number(text(name)), isChecked: (name: string) => data.has(name) }
}
