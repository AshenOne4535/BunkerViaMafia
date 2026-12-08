import { useState } from 'react'
import { confirmNightReady } from '../api/night'
import './NightWaiting.css'

// Task 27 & 30: ekran oczekiwania Ocalałego – potwierdza gotowość telefonu, żeby licznik na TV nie zdradzał ról.
export default function NightWaiting({
  roomCode,
  playerId,
  day,
  timeLeft,
  isReady = false,
  onReadyConfirmed,
}) {
  const [localReady, setLocalReady] = useState(false)
  const [sending, setSending] = useState(false)
  const [error, setError] = useState('')

  const confirmed = isReady || localReady

  const handleConfirmReady = async () => {
    if (confirmed || sending || !roomCode || !playerId) return
    setSending(true)
    setError('')
    try {
      await confirmNightReady({ roomCode, playerId })
      setLocalReady(true)
      onReadyConfirmed?.()
    } catch (err) {
      setError(err.message || 'Nie udało się potwierdzić gotowości.')
    } finally {
      setSending(false)
    }
  }

  return (
    <section className="nightwait" aria-labelledby="nightwait-title" role="status" aria-live="polite">
      <span className="nightwait__moon" aria-hidden="true">
        <svg width="44" height="44" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round">
          <path d="M21 12.79A9 9 0 1 1 11.21 3 7 7 0 0 0 21 12.79z" />
        </svg>
      </span>
      <p className="nightwait__kicker">NOC {day}</p>
      <h2 id="nightwait-title" className="nightwait__title">
        {confirmed ? 'GOTOWOŚĆ POTWIERDZONA' : 'POTWIERDŹ EKRAN NOCY'}
      </h2>
      <p className="nightwait__text">
        Tej nocy nie masz specjalnej akcji, ale każdy gracz zatwierdza swój ekran, aby licznik na
        telewizorze nie zdradził tajnych ról. Nie pokazuj nikomu telefonu.
      </p>

      {confirmed ? (
        <p className="nightwait__done">ZATWIERDZONO — CZEKAJ NA RAPORT PORANNY</p>
      ) : (
        <button
          type="button"
          className="nightwait__btn"
          disabled={sending}
          onClick={handleConfirmReady}
        >
          {sending ? 'POTWIERDZANIE…' : 'JESTEM GOTOWY'}
        </button>
      )}

      {error && (
        <p className="nightwait__error" role="alert">
          {error}
        </p>
      )}

      <p className="nightwait__timer">
        DO PORANKA: <strong>{timeLeft}</strong>
      </p>
    </section>
  )
}
