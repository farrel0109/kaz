import './landing.css'
import { useEffect, useRef, useState } from 'react'
import { getBusinessOptions } from './api'
import { LoginForm, NewBusinessForm } from './BusinessForms'
import { DemoPreview } from './DemoPreview'
import { Horizon } from './Horizon'
import { LandingSections } from './LandingSections'
import { usePointerLight, useReveal } from './motion'

interface Props {
  isOpening: boolean
  notice: string | null
  onOpenDemo: () => void
  onCreated: (code: string) => void
  onLoggedIn: (token: string) => void
}

export function StartPage({ isOpening, notice, onOpenDemo, onCreated, onLoggedIn }: Props) {
  const pageRef = useRef<HTMLDivElement>(null)
  useReveal(pageRef)
  usePointerLight(pageRef)
  const [form, setForm] = useState<'create' | 'login' | null>(null)
  const openerRef = useRef<HTMLButtonElement>(null)
  const [isCreationOpen, setIsCreationOpen] = useState(true)

  useEffect(() => {
    const abort = new AbortController()
    // Jika gagal dibaca, tombolnya tetap ada dan server yang menolak.
    getBusinessOptions(abort.signal).then(
      (options) => setIsCreationOpen(options.isCreationOpen),
      () => {},
    )
    return () => abort.abort()
  }, [])

  // Muat ulang selalu mulai dari atas: posisi lama tidak dikembalikan, dan #cara-kerja dari menu tidak tertinggal di alamat.
  useEffect(() => {
    const clearHash = () => {
      if (window.location.hash) window.history.replaceState(null, '', window.location.pathname)
    }
    clearHash()
    window.history.scrollRestoration = 'manual'
    window.addEventListener('hashchange', clearHash)
    return () => {
      window.history.scrollRestoration = 'auto'
      window.removeEventListener('hashchange', clearHash)
    }
  }, [])

  // Formulirnya ada di bawah judul, jadi halaman digulir supaya semua isiannya terlihat.
  useEffect(() => {
    if (form) pageRef.current?.querySelector('.hero > .slip')?.scrollIntoView()
  }, [form])

  function openForm(next: 'create' | 'login', opener: HTMLButtonElement) {
    openerRef.current = opener
    setForm(next)
  }

  /** Tanpa ini, fokus keyboard hilang bersama formulirnya. */
  function closeForm() {
    setForm(null)
    openerRef.current?.focus()
  }

  const demoButton = (
    <button type="button" className="button button-glow" onClick={onOpenDemo} disabled={isOpening}>
      {isOpening ? 'Menyiapkan demo…' : 'Coba demo'}
    </button>
  )

  return (
    <div className="landing" ref={pageRef}>
      <header className="landing-nav">
        <p className="brand">KaZ</p>
        <nav aria-label="Bagian halaman">
          <a href="#cara-kerja">Cara kerja</a>
          <a href="#kendali">Kendali Anda</a>
          <a href="#tanya-jawab">Tanya jawab</a>
        </nav>
        <button type="button" className="button" aria-expanded={form === 'login'} onClick={(event) => openForm('login', event.currentTarget)}>
          Masuk dengan kode
        </button>
      </header>

      <main>
        <div className="hero">
          <div className="hero-intro">
            <Horizon />
            <p className="pill">Untuk Gen Z yang mengelola grosir kecil</p>
            <h1>
              <span>Gaji sebentar lagi jatuh tempo,</span> <span>kas belum cukup.</span>
            </h1>
            <p className="lead">
              KaZ menyusun siapa yang ditagih dan PO mana yang ditunda supaya kas cukup pada waktunya. Setiap aksi menunggu keputusan
              Anda.
            </p>
            <div className="buttons">
              {demoButton}
              {isCreationOpen && (
                <button type="button" className="button" aria-expanded={form === 'create'} onClick={(event) => openForm('create', event.currentTarget)}>
                  Mulai untuk usaha saya
                </button>
              )}
            </div>
            <p className="hero-note">
              Demo langsung terbuka, semua nama dan angkanya fiktif.{!isCreationOpen && ' Pembuatan usaha baru sedang ditutup.'}
            </p>
            <p className="notice" role="alert" hidden={!notice}>
              {notice}
            </p>
          </div>
          {form === 'create' && <NewBusinessForm onCreated={onCreated} onCancel={closeForm} />}
          {form === 'login' && <LoginForm onOpen={onLoggedIn} onCancel={closeForm} />}
          {form === null && <DemoPreview />}
        </div>

        <LandingSections />

        <section className="closing reveal" aria-labelledby="closing-title">
          <Horizon />
          <h2 id="closing-title">Kelola kas grosir ala Gen Z, tanpa drama.</h2>
          {demoButton}
          {/* Pesan yang sama sudah dibacakan di atas. Di sini supaya terlihat di dekat tombolnya. */}
          {notice && (
            <p className="notice" aria-hidden="true">
              {notice}
            </p>
          )}
          <p className="wordmark" aria-hidden="true">
            KaZ
          </p>
        </section>
      </main>

      <footer className="landing-foot">
        <p>KaZ, agen kas untuk grosir kecil</p>
        <p>Nama toko, supplier, dan angka kas di halaman ini fiktif.</p>
      </footer>
    </div>
  )
}
