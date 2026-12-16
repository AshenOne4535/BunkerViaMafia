import { useEffect, useRef, useState } from 'react'
import { getNightStatus, getRoomNightPlayers, submitNightAction } from '../api/night'
import './NightPanel.css'

// Teksty i wariant kolorystyczny panelu dla każdej roli z akcją nocną.
// Task 24: Zdrajca (sabotaż), Task 27 & 30: Lekarz (ochrona, w tym siebie) i Naukowiec (śledztwo).
const ROLE_CONFIG = {
  Traitor: {
    tone: 'danger',
    kicker: 'AKCJA ZDRAJCY',
    title: 'WYBIERZ OFIARĘ',
    hint: 'Wybrany gracz straci głos po sabotażu. Wybór możesz zatwierdzić tylko raz.',
    listLabel: 'Lista możliwych ofiar',
    confirm: 'ZATWIERDŹ OFIARĘ',
    done: 'WYBÓR ZAPISANY',
    blockedTag: 'SOJUSZNIK',
    error: 'Nie udało się zapisać wyboru ofiary.',
  },
  Doctor: {
    tone: 'ok',
    kicker: 'AKCJA LEKARZA',
    title: 'WYBIERZ PACJENTA',
    hint: 'Możesz chronić dowolnego gracza (także siebie), ale nie tę samą osobę dwie noce z rzędu.',
    listLabel: 'Lista graczy do ochrony',
    confirm: 'ZATWIERDŹ OCHRONĘ',
    done: 'OCHRONA ZAPISANA',
    blockedTag: 'CHRONIONY WCZORAJ',
    error: 'Nie udało się zapisać wyboru pacjenta.',
  },
  Scientist: {
    tone: 'ok',
    kicker: 'AKCJA NAUKOWCA',
    title: 'WYBIERZ GRACZA DO BADANIA',
    hint: 'Wynik śledztwa otrzymasz prywatnie po zakończeniu nocy. Nie można badać tej samej osoby ponownie.',
    listLabel: 'Lista graczy do zbadania',
    confirm: 'ZATWIERDŹ BADANIE',
    done: 'BADANIE ZAPISANE',
    blockedTag: 'JUŻ ZBADANY',
    error: 'Nie udało się zapisać wyboru gracza.',
  },
}

export default function NightPanel({
  role = 'Traitor',
  roomCode,
  playerId,
  confirmedVictimId = null,
  allyTarget = null,
  onVictimConfirmed,
}) {
  const [players, setPlayers] = useState([])
  const [blockedIds, setBlockedIds] = useState([])
  const [status, setStatus] = useState('loading') // loading | ready | error
  const [selectedId, setSelectedId] = useState(null)
  const [localConfirmedId, setLocalConfirmedId] = useState(null)
  const [sending, setSending] = useState(false)
  const [error, setError] = useState('')
  const [attempt, setAttempt] = useState(0)
  const [serverMessage, setServerMessage] = useState('')

  const cfg = ROLE_CONFIG[role] ?? ROLE_CONFIG.Traitor
  const activeConfirmedId = confirmedVictimId ?? localConfirmedId
  const onConfirmedRef = useRef(onVictimConfirmed)

  useEffect(() => {
    onConfirmedRef.current = onVictimConfirmed
  }, [onVictimConfirmed])

  useEffect(() => {
    let cancelled = false
    const includeSelf = role === 'Doctor'

    Promise.all([
      getRoomNightPlayers(roomCode, playerId, includeSelf),
      getNightStatus(roomCode, playerId).catch(() => null),
    ])
      .then(([list, nightStatus]) => {
        if (cancelled) return
        setPlayers(list)

        if (nightStatus) {
          const blocked = Array.isArray(nightStatus.blockedTargetIds)
            ? nightStatus.blockedTargetIds.map((id) => String(id).toLowerCase())
            : []
          setBlockedIds(blocked)

          if (nightStatus.mySubmittedAction?.targetPlayerId) {
            const submittedTargetId = nightStatus.mySubmittedAction.targetPlayerId
            setLocalConfirmedId(submittedTargetId)
            onConfirmedRef.current?.(submittedTargetId)
          }
        }

        setStatus('ready')
      })
      .catch(() => {
        if (!cancelled) setStatus('error')
      })

    return () => {
      cancelled = true
    }
  }, [roomCode, playerId, role, attempt])

  const handleRetry = () => {
    setStatus('loading')
    setAttempt((n) => n + 1)
  }

  const handleConfirm = async () => {
    if (!selectedId || sending || activeConfirmedId) return
    setSending(true)
    setError('')
    try {
      const result = await submitNightAction({
        roomCode,
        playerId,
        targetPlayerId: selectedId,
        role,
      })
      setServerMessage(typeof result?.message === 'string' ? result.message : '')
      setLocalConfirmedId(selectedId)
      onVictimConfirmed?.(selectedId)
    } catch (err) {
      setError(err.message || cfg.error)
    } finally {
      setSending(false)
    }
  }

  const blockedSet = new Set(blockedIds)
  const confirmed = players.find(
    (p) => String(p.id).toLowerCase() === String(activeConfirmedId ?? '').toLowerCase()
  )

  return (
    <section className={`night night--${cfg.tone}`} aria-labelledby="night-title">
      <p className="night__kicker">{cfg.kicker}</p>
      <h2 id="night-title" className="night__title">
        {cfg.title}
      </h2>
      <p className="night__hint">{cfg.hint}</p>

      {role === 'Traitor' && allyTarget?.targetNickname && (
        <p className="night__ally-hint" role="status">
          Drugi Zdrajca ({allyTarget.byNickname}) wskazał cel: <strong>{allyTarget.targetNickname}</strong>
        </p>
      )}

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

      {status === 'ready' && players.length === 0 && (
        <p className="night__status">Brak dostępnych graczy w pokoju.</p>
      )}

      {status === 'ready' && confirmed && (
        <p className="night__done" role="status">
          {cfg.done}: <strong>{confirmed.nickname}{confirmed.isSelf ? ' (TY)' : ''}</strong>
          {serverMessage && <span className="night__server-msg">{serverMessage}</span>}
        </p>
      )}

      {status === 'ready' && !confirmed && players.length > 0 && (
        <>
          <ul className="night__list" role="radiogroup" aria-label={cfg.listLabel}>
            {players.map((p) => {
              const isBlocked = blockedSet.has(String(p.id).toLowerCase())
              const active = !isBlocked && selectedId === p.id
              return (
                <li key={p.id}>
                  <button
                    type="button"
                    role="radio"
                    aria-checked={active}
                    disabled={sending || isBlocked}
                    className={`night__option${active ? ' night__option--active' : ''}${isBlocked ? ' night__option--blocked' : ''}`}
                    onClick={() => {
                      if (!isBlocked) setSelectedId(p.id)
                    }}
                  >
                    <span className="night__radio" aria-hidden="true" />
                    <span className="night__name">
                      {p.nickname}
                      {p.isSelf ? ' (TY)' : ''}
                    </span>
                    {isBlocked && <span className="night__blocked-tag">{cfg.blockedTag}</span>}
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
