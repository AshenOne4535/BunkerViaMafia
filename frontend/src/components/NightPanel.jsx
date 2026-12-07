import { useEffect, useState } from 'react'
import { getOtherPlayers } from '../api/notes'
import { submitNightAction } from '../api/night'
import './NightPanel.css'

// Teksty i wariant kolorystyczny panelu dla każdej roli z akcją nocną.
// Task 24: Zdrajca (sabotaż), Task 27: Lekarz (ochrona) i Naukowiec (śledztwo).
const ROLE_CONFIG = {
  Traitor: {
    tone: 'danger',
    kicker: 'AKCJA ZDRAJCY',
    title: 'WYBIERZ OFIARĘ',
    hint: 'Wybrany gracz straci głos po sabotażu. Wybór możesz zatwierdzić tylko raz.',
    listLabel: 'Lista możliwych ofiar',
    confirm: 'ZATWIERDŹ OFIARĘ',
    done: 'WYBÓR ZAPISANY',
    error: 'Nie udało się zapisać wyboru ofiary.',
  },
  Doctor: {
    tone: 'ok',
    kicker: 'AKCJA LEKARZA',
    title: 'WYBIERZ PACJENTA',
    hint: 'Wybrany gracz będzie tej nocy chroniony przed sabotażem. Wybór możesz zatwierdzić tylko raz.',
    listLabel: 'Lista graczy do ochrony',
    confirm: 'ZATWIERDŹ OCHRONĘ',
    done: 'OCHRONA ZAPISANA',
    error: 'Nie udało się zapisać wyboru pacjenta.',
  },
  Scientist: {
    tone: 'ok',
    kicker: 'AKCJA NAUKOWCA',
    title: 'WYBIERZ GRACZA DO BADANIA',
    hint: 'Wynik śledztwa otrzymasz prywatnie po zakończeniu nocy. Wybór możesz zatwierdzić tylko raz.',
    listLabel: 'Lista graczy do zbadania',
    confirm: 'ZATWIERDŹ BADANIE',
    done: 'BADANIE ZAPISANE',
    error: 'Nie udało się zapisać wyboru gracza.',
  },
}

// Nocny panel akcji – wybór celu przez rolę z akcją nocną.
// Pokazujemy go tylko w fazie nocy i tylko rolom Zdrajca / Lekarz / Naukowiec (decyduje o tym YourCard).
export default function NightPanel({
  role = 'Traitor',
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

  const cfg = ROLE_CONFIG[role] ?? ROLE_CONFIG.Traitor
  const [serverMessage, setServerMessage] = useState('')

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
      const result = await submitNightAction({ roomCode, playerId, targetPlayerId: selectedId })
      setServerMessage(typeof result?.message === 'string' ? result.message : '')
      setLocalConfirmedId(selectedId)
      onVictimConfirmed?.(selectedId)
    } catch (err) {
      setError(err.message || cfg.error)
    } finally {
      setSending(false)
    }
  }

  const confirmed = players.find((p) => p.id === activeConfirmedId)

  return (
    <section className={`night night--${cfg.tone}`} aria-labelledby="night-title">
      <p className="night__kicker">{cfg.kicker}</p>
      <h2 id="night-title" className="night__title">
        {cfg.title}
      </h2>
      <p className="night__hint">{cfg.hint}</p>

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
          {cfg.done}: <strong>{confirmed.nickname}</strong>
          {serverMessage && <span className="night__server-msg">{serverMessage}</span>}
        </p>
      )}

      {status === 'ready' && !confirmed && (
        <>
          <ul className="night__list" role="radiogroup" aria-label={cfg.listLabel}>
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
            {sending ? 'ZAPISYWANIE…' : cfg.confirm}
          </button>
        </>
      )}
    </section>
  )
}
