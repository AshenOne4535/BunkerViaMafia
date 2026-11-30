import { useEffect, useState } from 'react'
import { getOtherPlayers } from '../api/notes'
import { submitNightAction } from '../api/night'
import './NightPanel.css'

// Task 24: nocny panel Zdrajcy – wybór ofiary sabotażu.
// Pokazujemy go tylko Zdrajcy i tylko w fazie nocy (decyduje o tym YourCard).
export default function NightPanel({
  roomCode,
  playerId,
  confirmedVictimId = null,
  onVictimConfirmed,
}) {
  const [players, setPlayers] = useState([])
  const [status, setStatus] = useState('loading') // loading | ready | error
  const [selectedId, setSelectedId] = useState(null)
  const [sending, setSending] = useState(false)
  const [localConfirmedId, setLocalConfirmedId] = useState(confirmedVictimId)
  const [error, setError] = useState('')
  const [attempt, setAttempt] = useState(0)

  const activeConfirmedId = confirmedVictimId ?? localConfirmedId

  useEffect(() => {
    let cancelled = false
    getOtherPlayers(roomCode, playerId)
      .then((list) => {
        if (cancelled) return
        setPlayers(list)
        setStatus('ready')
      })
      .catch(() => {
        if (!cancelled) setStatus('error')
      })
    return () => {
      cancelled = true
    }
  }, [roomCode, playerId, attempt])

  const handleRetry = () => {
    setStatus('loading')
    setAttempt((n) => n + 1)
  }

  const handleConfirm = async () => {
    if (!selectedId || sending) return
    setSending(true)
    setError('')
    try {
      await submitNightAction({ roomCode, playerId, targetPlayerId: selectedId })
      setLocalConfirmedId(selectedId)
      onVictimConfirmed?.(selectedId)
    } catch (err) {
      setError(err.message || 'Nie udało się zapisać wyboru ofiary.')
    } finally {
      setSending(false)
    }
  }

  const confirmed = players.find((p) => p.id === activeConfirmedId)

  return (
    <section className="night" aria-labelledby="night-title">
      <p className="night__kicker">AKCJA ZDRAJCY</p>
      <h2 id="night-title" className="night__title">
        WYBIERZ OFIARĘ
      </h2>
      <p className="night__hint">Wybrany gracz straci głos po sabotażu. Wybór możesz zatwierdzić tylko raz.</p>

      {status === 'loading' && (
        <p className="night__status" role="status">
          ŁADOWANIE GRACZY…
        </p>
      )}

      {status === 'error' && (
        <div className="night__status-wrap">
          <p className="night__status night__status--error" role="alert">
            NIE UDAŁO SIĘ POBRAĆ GRACZY
          </p>
          <button type="button" className="night__retry" onClick={handleRetry}>
            SPRÓBUJ PONOWNIE
          </button>
        </div>
      )}

      {status === 'ready' && confirmed && (
        <p className="night__done" role="status">
          WYBÓR ZAPISANY: <strong>{confirmed.nickname}</strong>
        </p>
      )}

      {status === 'ready' && !confirmed && (
        <>
          <ul className="night__list" role="radiogroup" aria-label="Lista możliwych ofiar">
            {players.map((p) => {
              const active = selectedId === p.id
              return (
                <li key={p.id}>
                  <button
                    type="button"
                    role="radio"
                    aria-checked={active}
                    className={`night__option${active ? ' night__option--active' : ''}`}
                    disabled={sending}
                    onClick={() => setSelectedId(p.id)}
                  >
                    <span className="night__radio" aria-hidden="true" />
                    <span className="night__name">{p.nickname}</span>
                  </button>
                </li>
              )
            })}
          </ul>

          {error && (
            <p className="night__error" role="alert">
              {error}
            </p>
          )}

          <button
            type="button"
            className="night__confirm"
            disabled={!selectedId || sending}
            onClick={handleConfirm}
          >
            {sending ? 'ZAPISYWANIE…' : 'ZATWIERDŹ OFIARĘ'}
          </button>
        </>
      )}
    </section>
  )
}
