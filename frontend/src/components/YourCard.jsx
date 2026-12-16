import { useEffect, useRef, useState } from 'react'
import { getMyCard, revealMyTraitCard } from '../api/myCard'
import { fetchPlayerSession, mapSessionSnapshotToCard } from '../api/playerSession'
import './YourCard.css'
import * as signalR from '@microsoft/signalr'
import NotesPanel from './NotesPanel'
import NightPanel from './NightPanel'
import NightWaiting from './NightWaiting'
import GameOverPanel from './GameOverPanel'

const API_URL = import.meta.env.VITE_API_URL || 'https://localhost:7110'
const RECONNECT_DELAYS = [0, 1000, 2000, 5000, 10000, 15000]

// Role z backendu (SecretRole) -> tekst na banerze.
const ROLES = {
  Survivor: { label: 'OCALAŁY' },
  Traitor: { label: 'ZDRAJCA' },
  Doctor: { label: 'LEKARZ' },
  Scientist: { label: 'NAUKOWIEC' },
}

// Role z akcją nocną (Task 24: Zdrajca, Task 27: Lekarz i Naukowiec).
const NIGHT_ACTION_ROLES = ['Traitor', 'Doctor', 'Scientist']

// Task 40: zdarzenia SignalR oznaczające restart pokoju po finale (Task 37 / 39) -> powrót do poczekalni.
const ROOM_RESET_EVENTS = ['GameRestarted', 'RoomReset', 'GameReset', 'ReturnedToLobby']

// Fazy gry (GamePhase) -> podpis pod paskiem górnym.
const PHASES = {
  Lobby: { label: 'POCZEKALNIA', night: false },
  DayDiscussion: { label: 'FAZA DNIA: DYSKUSJA', night: false },
  NightActions: { label: 'FAZA NOCY', night: true },
  FinalVoting: { label: 'GŁOSOWANIE KOŃCOWE', night: false },
  Ended: { label: 'KONIEC GRY', night: false },
}

// Kategorie kart (TraitCategory) -> podpis i ikona; kolejność = kolejność siatki.
const TRAITS = {
  Profession: { label: 'ZAWÓD', icon: 'wrench' },
  Health: { label: 'ZDROWIE', icon: 'heart' },
  Phobia: { label: 'FOBIA', icon: 'bug' },
  Hobby: { label: 'HOBBY', icon: 'gamepad' },
  Equipment: { label: 'EKWIPUNEK', icon: 'backpack' },
  AgeAndGender: { label: 'WIEK I PŁEĆ', icon: 'user' },
}

const ICON_PATHS = {
  eye: (
    <>
      <path d="M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7S2 12 2 12z" />
      <circle cx="12" cy="12" r="3" />
    </>
  ),
  'eye-off': (
    <>
      <path d="M17.94 17.94A10.07 10.07 0 0 1 12 20c-7 0-11-8-11-8a18.45 18.45 0 0 1 5.06-5.94M9.9 4.24A9.12 9.12 0 0 1 12 4c7 0 11 8 11 8a18.5 18.5 0 0 1-2.16 3.19m-6.72-1.07a3 3 0 1 1-4.24-4.24" />
      <line x1="1" y1="1" x2="23" y2="23" />
    </>
  ),
  sun: (
    <>
      <circle cx="12" cy="12" r="5" />
      <path d="M12 1v2M12 21v2M4.22 4.22l1.42 1.42M18.36 18.36l1.42 1.42M1 12h2M21 12h2M4.22 19.78l1.42-1.42M18.36 5.64l1.42-1.42" />
    </>
  ),
  moon: <path d="M21 12.79A9 9 0 1 1 11.21 3 7 7 0 0 0 21 12.79z" />,
  clock: (
    <>
      <circle cx="12" cy="12" r="10" />
      <polyline points="12 6 12 12 16 14" />
    </>
  ),
  wrench: (
    <path d="M14.7 6.3a1 1 0 0 0 0 1.4l1.6 1.6a1 1 0 0 0 1.4 0l3.77-3.77a6 6 0 0 1-7.94 7.94l-6.91 6.91a2.12 2.12 0 0 1-3-3l6.91-6.91a6 6 0 0 1 7.94-7.94l-3.76 3.76z" />
  ),
  heart: (
    <path d="M20.84 4.61a5.5 5.5 0 0 0-7.78 0L12 5.67l-1.06-1.06a5.5 5.5 0 0 0-7.78 7.78l1.06 1.06L12 21.23l7.78-7.78 1.06-1.06a5.5 5.5 0 0 0 0-7.78z" />
  ),
  bug: (
    <>
      <path d="m8 2 1.88 1.88" />
      <path d="M14.12 3.88 16 2" />
      <path d="M9 7.13v-1a3.003 3.003 0 1 1 6 0v1" />
      <path d="M12 20c-3.3 0-6-2.7-6-6v-3a4 4 0 0 1 4-4h4a4 4 0 0 1 4 4v3c0 3.3-2.7 6-6 6" />
      <path d="M12 20v-9" />
      <path d="M6.53 9C4.6 8.8 3 7.1 3 5" />
      <path d="M6 13H2" />
      <path d="M3 21c0-2.1 1.7-3.9 3.8-4" />
      <path d="M20.97 5c0 2.1-1.6 3.8-3.5 4" />
      <path d="M22 13h-4" />
      <path d="M17.2 17c2.1.1 3.8 1.9 3.8 4" />
    </>
  ),
  gamepad: (
    <>
      <line x1="6" x2="10" y1="11" y2="11" />
      <line x1="8" x2="8" y1="9" y2="13" />
      <line x1="15" x2="15.01" y1="12" y2="12" />
      <line x1="18" x2="18.01" y1="10" y2="10" />
      <path d="M17.32 5H6.68a4 4 0 0 0-3.978 3.59c-.006.052-.01.101-.017.152C2.604 9.416 2 14.456 2 16a3 3 0 0 0 3 3c1 0 1.5-.5 2-1l1.414-1.414A2 2 0 0 1 9.828 16h4.344a2 2 0 0 1 1.414.586L17 18c.5.5 1 1 2 1a3 3 0 0 0 3-3c0-1.545-.604-6.584-.685-7.258-.007-.05-.011-.1-.017-.151A4 4 0 0 0 17.32 5z" />
    </>
  ),
  backpack: (
    <>
      <path d="M4 10a4 4 0 0 1 4-4h8a4 4 0 0 1 4 4v10a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2z" />
      <path d="M9 6V4a2 2 0 0 1 2-2h2a2 2 0 0 1 2 2v2" />
      <path d="M8 21v-5a2 2 0 0 1 2-2h4a2 2 0 0 1 2 2v5" />
      <path d="M8 10h8" />
    </>
  ),
  user: (
    <>
      <path d="M20 21v-2a4 4 0 0 0-4-4H8a4 4 0 0 0-4 4v2" />
      <circle cx="12" cy="7" r="4" />
    </>
  ),
}

function Icon({ name, size = 18 }) {
  return (
    <svg
      width={size}
      height={size}
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
      focusable="false"
    >
      {ICON_PATHS[name]}
    </svg>
  )
}

function TraitTile({ trait, isSelected, disabled, disabledReason, onSelect }) {
  const meta = TRAITS[trait.category] ?? { label: trait.category, icon: 'user' }
  const known = trait.isRevealed
  const canReveal = !known && typeof trait.id === 'number' && !disabled && !disabledReason

  const content = (
    <>
      <div className="ycard__tile-top">
        <span className="ycard__tile-icon">
          <Icon name={meta.icon} size={22} />
        </span>
        <span className="ycard__tile-eye">
          {known && <span className="ycard__tile-dot" aria-hidden="true" />}
          <Icon name={known ? 'eye' : 'eye-off'} size={16} />
          <span className="sr-only">{known ? 'Znana wszystkim' : 'Ukryta przed innymi'}</span>
        </span>
      </div>
      <div>
        <p className="ycard__tile-label">{meta.label}</p>
        <p className="ycard__tile-value">{trait.value}</p>
        <p className="ycard__tile-state">
          {known
            ? trait.revealedOnDay
              ? `ODSŁONIĘTA • DZIEŃ\u00a0${trait.revealedOnDay}`
              : 'ODSŁONIĘTA'
            : disabledReason
              ? disabledReason
              : isSelected
                ? 'WYBRANA DO ODSŁONIĘCIA'
                : 'DOTKNIJ, ABY ODSŁONIĆ'}
        </p>
      </div>
    </>
  )

  if (known) {
    return <li className="ycard__tile ycard__tile--known">{content}</li>
  }

  return (
    <li className="ycard__tile-item">
      <button
        type="button"
        className={`ycard__tile ycard__tile--interactive${isSelected ? ' ycard__tile--selected' : ''}`}
        disabled={!canReveal}
        aria-pressed={isSelected}
        onClick={() => onSelect?.(trait)}
      >
        {content}
      </button>
    </li>
  )
}

export default function YourCard({
  roomCode,
  playerId,
  initialSession = null,
  onBackToLobby,
  onLeaveRoom,
}) {
  const [card, setCard] = useState(() => mapSessionSnapshotToCard(initialSession))
  const [loading, setLoading] = useState(() => !initialSession)
  const [error, setError] = useState('')
  const [connState, setConnState] = useState('connected') // connected | reconnecting | disconnected
  const [attempt, setAttempt] = useState(0)

  // Task 16: stan wyboru i odsłaniania karty cechy ze smartfona
  const [selectedTraitCategory, setSelectedTraitCategory] = useState(null)
  const [revealing, setRevealing] = useState(false)
  const [revealError, setRevealError] = useState('')

  // Task 21: zakladki Karta / Notatki
  const [tab, setTab] = useState('card')
  // Task 24, 27, 30 & 36: stan akcji nocnych, gotowości telefonu i prywatnych wyników ról przez SignalR
  const [nightVictimByDay, setNightVictimByDay] = useState(() => {
    const ns = initialSession?.nightStatus
    if (ns?.mySubmittedAction?.targetPlayerId && ns?.currentDay) {
      return { [ns.currentDay]: ns.mySubmittedAction.targetPlayerId }
    }
    return {}
  })
  const [nightReadyByDay, setNightReadyByDay] = useState(() => {
    const ns = initialSession?.nightStatus
    if (ns?.isMyPhoneReady && ns?.currentDay) {
      return { [ns.currentDay]: true }
    }
    return {}
  })
  const [allyTargetByDay, setAllyTargetByDay] = useState({})
  const [scientistReports, setScientistReports] = useState(
    () => initialSession?.nightStatus?.myInvestigationHistory ?? []
  )
  const [privateRoleResults, setPrivateRoleResults] = useState(
    () => initialSession?.nightStatus?.myPrivateRoleResults ?? []
  )
  const [reportsVisible, setReportsVisible] = useState(true)

  // Task 40: referencje, żeby handlery SignalR widziały aktualny callback i fazę bez restartu połączenia
  const backToLobbyRef = useRef(onBackToLobby)
  const leaveRoomRef = useRef(onLeaveRoom)
  const phaseRef = useRef(null)
  useEffect(() => {
    backToLobbyRef.current = onBackToLobby
    leaveRoomRef.current = onLeaveRoom
  }, [onBackToLobby, onLeaveRoom])
  useEffect(() => {
    phaseRef.current = card?.phase ?? null
  }, [card?.phase])

  useEffect(() => {
    let cancelled = false
    let connection = null

    const applyNightStatus = (statusDto) => {
      if (!statusDto) return
      if (statusDto.mySubmittedAction?.targetPlayerId && statusDto.currentDay) {
        setNightVictimByDay((prev) => ({
          ...prev,
          [statusDto.currentDay]: statusDto.mySubmittedAction.targetPlayerId,
        }))
      }
      if (statusDto.isMyPhoneReady && statusDto.currentDay) {
        setNightReadyByDay((prev) => ({
          ...prev,
          [statusDto.currentDay]: true,
        }))
      }
      if (Array.isArray(statusDto.myInvestigationHistory)) {
        setScientistReports(statusDto.myInvestigationHistory)
      }
      if (Array.isArray(statusDto.myPrivateRoleResults)) {
        setPrivateRoleResults(statusDto.myPrivateRoleResults)
      }
    }

    const loadFullSession = () =>
      fetchPlayerSession(roomCode, playerId)
        .then((snapshot) => {
          if (cancelled) return
          if (snapshot.currentPhase === 'Lobby') {
            backToLobbyRef.current?.({ auto: true })
            return
          }
          setCard(mapSessionSnapshotToCard(snapshot))
          applyNightStatus(snapshot.nightStatus)
          setError('')
        })
        .catch((err) => {
          if (cancelled) return
          if (err?.notFound) {
            leaveRoomRef.current?.()
            return
          }
          return getMyCard(roomCode, playerId)
            .then((data) => {
              if (cancelled) return
              setCard(data)
              setError('')
            })
            .catch(() => {
              if (!cancelled) setError('Nie udało się pobrać Twojej karty.')
            })
        })
        .finally(() => {
          if (!cancelled) setLoading(false)
        })

    loadFullSession()

    if (roomCode && playerId) {
      connection = new signalR.HubConnectionBuilder()
        .withUrl(`${API_URL}/hubs/game`)
        .withAutomaticReconnect(RECONNECT_DELAYS)
        .build()

      connection.on('SecretRoleAssigned', (payload) => {
        if (!cancelled && payload.role) {
          setCard((prev) => (prev ? { ...prev, role: payload.role } : prev))
        }
      })

      connection.on('TimerUpdated', (payload) => {
        if (!cancelled && payload) {
          if (payload.currentPhase === 'NightActions' || payload.currentPhase === 'Ended') {
            setSelectedTraitCategory(null)
          }
          setCard((prev) =>
            prev
              ? {
                  ...prev,
                  day: payload.currentDay ?? prev.day,
                  phase: payload.currentPhase ?? prev.phase,
                  timeLeft: payload.formattedTime ?? prev.timeLeft,
                }
              : prev
          )
        }
      })

      connection.on('PhaseChanged', (payload) => {
        if (!cancelled && payload) {
          // Task 40: Host zresetował pokój do Lobby -> telefon wraca do poczekalni
          if (payload.currentPhase === 'Lobby' && phaseRef.current && phaseRef.current !== 'Lobby') {
            backToLobbyRef.current?.({ auto: true })
            return
          }
          if (payload.currentPhase === 'NightActions' || payload.currentPhase === 'Ended') {
            setSelectedTraitCategory(null)
          }
          const myIdLower = String(playerId).toLowerCase()
          const hasSilencedList = Array.isArray(payload.silencedPlayers)
          const amSilenced = hasSilencedList
            ? payload.silencedPlayers.some((s) => String(s.playerId).toLowerCase() === myIdLower)
            : null

          setCard((prev) => {
            if (!prev) return prev
            const nextSilenced =
              amSilenced !== null
                ? amSilenced
                : payload.currentPhase === 'NightActions' ||
                    payload.currentPhase === 'FinalVoting' ||
                    payload.currentPhase === 'Ended'
                  ? false
                  : prev.isSilenced
            return {
              ...prev,
              day: payload.currentDay ?? payload.timer?.currentDay ?? prev.day,
              phase: payload.currentPhase ?? prev.phase,
              timeLeft: payload.timer?.formattedTime ?? prev.timeLeft,
              isSilenced: nextSilenced,
              silenceMessage: nextSilenced ? prev.silenceMessage : '',
            }
          })
        }
      })

      connection.on('YouWereSilenced', (payload) => {
        if (!cancelled && payload) {
          setCard((prev) =>
            prev
              ? {
                  ...prev,
                  isSilenced: true,
                  silenceMessage:
                    payload.message ||
                    'Padłeś ofiarą sabotażu! W tym dniu nie możesz zabierać głosu w dyskusji.',
                }
              : prev
          )
        }
      })

      connection.on('YourVoiceRestored', () => {
        if (!cancelled) {
          setCard((prev) =>
            prev ? { ...prev, isSilenced: false, silenceMessage: '' } : prev
          )
        }
      })

      connection.on('SilencedPlayersUpdated', (payload) => {
        if (!cancelled && payload && Array.isArray(payload.silencedPlayers)) {
          const myIdLower = String(playerId).toLowerCase()
          const amSilenced = payload.silencedPlayers.some(
            (s) => String(s.playerId).toLowerCase() === myIdLower
          )
          setCard((prev) =>
            prev
              ? {
                  ...prev,
                  isSilenced: amSilenced,
                  silenceMessage: amSilenced ? prev.silenceMessage : '',
                }
              : prev
          )
        }
      })

      connection.on('CardRevealed', (payload) => {
        if (
          !cancelled &&
          payload?.playerId &&
          String(payload.playerId).toLowerCase() === String(playerId).toLowerCase() &&
          payload.card
        ) {
          setCard((prev) => {
            if (!prev) return prev
            return {
              ...prev,
              traits: prev.traits.map((t) =>
                t.id === payload.card.id || t.category === payload.card.category
                  ? {
                      ...t,
                      isRevealed: true,
                      revealedOnDay: payload.card.revealedOnDay ?? payload.day ?? prev.day,
                    }
                  : t
              ),
            }
          })
        }
      })

      // Task 40: restart pokoju po finale -> powrót do poczekalni
      ROOM_RESET_EVENTS.forEach((eventName) => {
        connection.on(eventName, () => {
          if (!cancelled) backToLobbyRef.current?.({ auto: true })
        })
      })

      // Task 40: Host od razu rozdał role na nową partię -> przeładuj kartę gracza
      connection.on('RolesAssigned', () => {
        if (!cancelled && phaseRef.current === 'Ended') {
          setTab('card')
          setNightVictimByDay({})
          setNightReadyByDay({})
          setAllyTargetByDay({})
          setScientistReports([])
          setPrivateRoleResults([])
          setLoading(true)
          setAttempt((n) => n + 1)
        }
      })

      // Task 30: Synchronizacja stanu Nocy i prywatnych wyników ról (Naukowiec / Lekarz / Zdrajca)
      connection.on('NightStatusSynced', (statusDto) => {
        if (cancelled || !statusDto) return

        if (statusDto.mySubmittedAction?.targetPlayerId && statusDto.currentDay) {
          setNightVictimByDay((prev) => ({
            ...prev,
            [statusDto.currentDay]: statusDto.mySubmittedAction.targetPlayerId,
          }))
        }

        if (statusDto.isMyPhoneReady && statusDto.currentDay) {
          setNightReadyByDay((prev) => ({
            ...prev,
            [statusDto.currentDay]: true,
          }))
        }

        if (Array.isArray(statusDto.myInvestigationHistory)) {
          setScientistReports(statusDto.myInvestigationHistory)
        }

        if (Array.isArray(statusDto.myPrivateRoleResults)) {
          setPrivateRoleResults(statusDto.myPrivateRoleResults)
        }
      })

      connection.on('ScientistInvestigationResult', (report) => {
        if (cancelled || !report) return
        setReportsVisible(true)
        setScientistReports((prev) => {
          const exists = prev.some(
            (r) =>
              r.nightDay === report.nightDay &&
              String(r.targetPlayerId).toLowerCase() === String(report.targetPlayerId).toLowerCase()
          )
          return exists ? prev : [...prev, report]
        })
      })

      connection.on('PrivateNightRoleResult', (resultDto) => {
        if (cancelled || !resultDto) return
        setReportsVisible(true)
        setPrivateRoleResults((prev) => {
          const exists = prev.some(
            (r) => r.nightDay === resultDto.nightDay && r.eventType === resultDto.eventType
          )
          return exists ? prev : [...prev, resultDto]
        })
      })

      connection.on('DoctorProtectionResult', (payload) => {
        if (cancelled || !payload) return
        setReportsVisible(true)
        setPrivateRoleResults((prev) => {
          const exists = prev.some(
            (r) => r.nightDay === payload.nightDay && r.eventType === 'DoctorProtectionResult'
          )
          if (exists) return prev
          return [
            ...prev,
            {
              nightDay: payload.nightDay,
              effectiveOnDay: payload.effectiveOnDay,
              eventType: 'DoctorProtectionResult',
              titlePl: payload.preventedSabotage
                ? `OCHRONA SKUTECZNA (NOC ${payload.nightDay})`
                : `RAPORT MEDYCZNY (NOC ${payload.nightDay})`,
              messagePl: payload.message,
              tone: 'ok',
              targetPlayerId: payload.protectedPlayerId,
              targetNickname: payload.protectedNickname,
              preventedSabotage: payload.preventedSabotage,
            },
          ]
        })
      })

      connection.on('TraitorSabotageResult', (payload) => {
        if (cancelled || !payload) return
        setReportsVisible(true)
        setPrivateRoleResults((prev) => {
          const exists = prev.some(
            (r) => r.nightDay === payload.nightDay && r.eventType === 'TraitorSabotageResult'
          )
          if (exists) return prev
          return [
            ...prev,
            {
              nightDay: payload.nightDay,
              effectiveOnDay: payload.effectiveOnDay,
              eventType: 'TraitorSabotageResult',
              titlePl: payload.succeeded
                ? `SABOTAŻ UDANY (NOC ${payload.nightDay})`
                : `SABOTAŻ UDAREMNIONY (NOC ${payload.nightDay})`,
              messagePl: payload.message,
              tone: payload.succeeded ? 'danger' : 'warn',
              targetPlayerId: payload.targetPlayerId,
              targetNickname: payload.targetNickname,
              preventedSabotage: payload.wasBlockedByDoctor,
            },
          ]
        })
      })

      connection.on('TraitorTargetSelected', (payload) => {
        if (cancelled || !payload?.nightDay) return
        setAllyTargetByDay((prev) => ({ ...prev, [payload.nightDay]: payload }))
      })

      connection.on('PlayerSessionSynced', (snapshot) => {
        if (cancelled || !snapshot) return
        if (snapshot.currentPhase === 'Lobby') {
          backToLobbyRef.current?.({ auto: true })
          return
        }
        setCard(mapSessionSnapshotToCard(snapshot))
        applyNightStatus(snapshot.nightStatus)
      })

      connection.onreconnecting(() => {
        if (!cancelled) setConnState('reconnecting')
      })

      connection.onreconnected(() => {
        if (cancelled) return
        setConnState('connected')
        connection
          .invoke('RegisterPlayerConnection', roomCode, playerId)
          .catch((err) => console.error('SignalR phone reconnect error:', err))
        loadFullSession()
      })

      connection.onclose(() => {
        if (!cancelled) setConnState('disconnected')
      })

      connection
        .start()
        .then(() => {
          if (!cancelled) setConnState('connected')
          return connection.invoke('RegisterPlayerConnection', roomCode, playerId)
        })
        .catch((err) => {
          console.error('SignalR phone error:', err)
          if (!cancelled) setConnState('disconnected')
        })

      // Task 36: Automatyczne wznowienie połączenia po odblokowaniu ekranu telefonu lub powrocie Wi-Fi/LTE
      const handleWakeOrOnline = () => {
        if (cancelled || !connection) return
        if (connection.state === signalR.HubConnectionState.Disconnected) {
          setConnState('reconnecting')
          connection
            .start()
            .then(() => {
              if (!cancelled) setConnState('connected')
              return connection.invoke('RegisterPlayerConnection', roomCode, playerId)
            })
            .then(() => loadFullSession())
            .catch(() => {
              if (!cancelled) setConnState('disconnected')
            })
        }
      }

      const handleVisibility = () => {
        if (document.visibilityState === 'visible') handleWakeOrOnline()
      }

      window.addEventListener('online', handleWakeOrOnline)
      document.addEventListener('visibilitychange', handleVisibility)

      return () => {
        cancelled = true
        window.removeEventListener('online', handleWakeOrOnline)
        document.removeEventListener('visibilitychange', handleVisibility)
        if (connection) connection.stop()
      }
    }

    return () => {
      cancelled = true
    }
  }, [roomCode, playerId, attempt])

  const retry = () => {
    setLoading((prev) => (card ? prev : true))
    setError('')
    setConnState('reconnecting')
    setAttempt((n) => n + 1)
  }

  const handleSelectTrait = (trait) => {
    if (revealing || trait.isRevealed) return
    setRevealError('')
    setSelectedTraitCategory((prev) => (prev === trait.category ? null : trait.category))
  }

  const handleConfirmReveal = async () => {
    if (!card || !selectedTraitCategory || revealing) return
    const targetTrait = card.traits.find((t) => t.category === selectedTraitCategory)
    if (!targetTrait || targetTrait.isRevealed || typeof targetTrait.id !== 'number') return

    setRevealing(true)
    setRevealError('')
    try {
      const response = await revealMyTraitCard({
        roomCode: roomCode ?? card.roomCode,
        playerId,
        traitCardId: targetTrait.id,
      })

      const revealedOnDay = response?.card?.revealedOnDay ?? card.day
      setCard((prev) => {
        if (!prev) return prev
        return {
          ...prev,
          traits: prev.traits.map((t) =>
            t.category === targetTrait.category
              ? { ...t, isRevealed: true, revealedOnDay }
              : t
          ),
        }
      })
      setSelectedTraitCategory(null)
    } catch (err) {
      setRevealError(err.message || 'Nie udało się odsłonić wybranej cechy.')
    } finally {
      setRevealing(false)
    }
  }

  if (loading) {
    return (
      <main className="ycard ycard--center">
        <p className="ycard__status" role="status">
          ŁADOWANIE KARTY…
        </p>
      </main>
    )
  }

  if (error || !card) {
    return (
      <main className="ycard ycard--center">
        <p className="ycard__status ycard__status--error" role="alert">
          {error || 'Brak danych karty.'}
        </p>
        <button type="button" className="ycard__retry" onClick={retry}>
          SPRÓBUJ PONOWNIE
        </button>
        {onLeaveRoom && (
          <button type="button" className="ycard__leave" onClick={onLeaveRoom}>
            OPUŚĆ POKÓJ
          </button>
        )}
      </main>
    )
  }

  const role = ROLES[card.role] ?? { label: 'BRAK ROLI' }
  const phase = PHASES[card.phase] ?? PHASES.Lobby
  const known = card.traits.filter((t) => t.isRevealed).length
  const disabledReason =
    card.phase === 'NightActions'
      ? 'ZABLOKOWANE W NOCY'
      : card.phase === 'Ended'
        ? 'GRA ZAKOŃCZONA'
        : card.phase === 'Lobby'
          ? 'CZEKAJ NA START GRY'
          : ''
  const selectedTrait = disabledReason
    ? null
    : card.traits.find((t) => t.category === selectedTraitCategory && !t.isRevealed)
  const selectedMeta = selectedTrait ? TRAITS[selectedTrait.category] : null

  return (
    <main className="ycard">
      <header className="ycard__top">
        <div className="ycard__day">
          <Icon name={phase.night ? 'moon' : card.phase === 'Ended' ? 'clock' : 'sun'} size={18} />
          {card.phase === 'Ended' ? 'KONIEC' : `${phase.night ? 'NOC' : 'DZIEŃ'} ${card.day}`}
        </div>
        <div className="ycard__timer">
          <span className="ycard__timer-time">{card.timeLeft}</span>
          <Icon name="clock" size={20} />
        </div>
      </header>

      <div className="ycard__phase">
        <span>{phase.label}</span>
        <span className="ycard__phase-code">{roomCode ?? card.roomCode}</span>
      </div>

      {connState !== 'connected' && (
        <div
          className={`ycard__conn${connState === 'disconnected' ? ' ycard__conn--lost' : ''}`}
          role="status"
          aria-live="polite"
        >
          <span>
            {connState === 'reconnecting'
              ? 'UTRATA POŁĄCZENIA — PONOWNE ŁĄCZENIE…'
              : 'BRAK POŁĄCZENIA Z SERWEREM'}
          </span>
          {connState === 'disconnected' && (
            <button type="button" className="ycard__conn-btn" onClick={retry}>
              POŁĄCZ
            </button>
          )}
        </div>
      )}

      {card.isSilenced && (
        <section className="ycard__silenced" role="status" aria-live="polite">
          <p className="ycard__silenced-title">POZBAWIONY GŁOSU (SABOTAŻ)</p>
          <p className="ycard__silenced-text">
            {card.silenceMessage ||
              'W tym dniu nie możesz mówić w dyskusji (tylko gesty). Nadal możesz odsłonić swoją kartę cechy.'}
          </p>
        </section>
      )}

      <nav className="ycard__tabs" role="tablist" aria-label="Widok telefonu">
        <button
          type="button"
          role="tab"
          aria-selected={tab === 'card'}
          className={`ycard__tab${tab === 'card' ? ' ycard__tab--active' : ''}`}
          onClick={() => setTab('card')}
        >
          KARTA
        </button>
        <button
          type="button"
          role="tab"
          aria-selected={tab === 'notes'}
          className={`ycard__tab${tab === 'notes' ? ' ycard__tab--active' : ''}`}
          onClick={() => setTab('notes')}
        >
          NOTATKI
        </button>
      </nav>

      {tab === 'notes' && <NotesPanel roomCode={roomCode ?? card.roomCode} playerId={playerId} />}

      {tab === 'card' && card.phase === 'Ended' && (
        <GameOverPanel roomCode={roomCode ?? card.roomCode} onBackToLobby={onBackToLobby} />
      )}

      {tab === 'card' && NIGHT_ACTION_ROLES.includes(card.role) && card.phase === 'NightActions' && (
        <NightPanel
          key={card.day}
          role={card.role}
          roomCode={roomCode ?? card.roomCode}
          playerId={playerId}
          confirmedVictimId={nightVictimByDay[card.day] ?? null}
          allyTarget={allyTargetByDay[card.day] ?? null}
          onVictimConfirmed={(victimId) =>
            setNightVictimByDay((prev) => ({ ...prev, [card.day]: victimId }))
          }
        />
      )}

      {tab === 'card' && card.role === 'Survivor' && card.phase === 'NightActions' && (
        <NightWaiting
          roomCode={roomCode ?? card.roomCode}
          playerId={playerId}
          day={card.day}
          timeLeft={card.timeLeft}
          isReady={Boolean(nightReadyByDay[card.day])}
          onReadyConfirmed={() =>
            setNightReadyByDay((prev) => ({ ...prev, [card.day]: true }))
          }
        />
      )}

      {tab === 'card' &&
        card.phase !== 'NightActions' &&
        card.role === 'Scientist' &&
        scientistReports.length > 0 && (
          <section className="ycard__dossier" aria-labelledby="ycard-dossier-title">
            <div className="ycard__dossier-head">
              <h2 id="ycard-dossier-title" className="ycard__dossier-title">
                TAJNE ŚLEDZTWO ({scientistReports.length})
              </h2>
              <button
                type="button"
                className="ycard__dossier-toggle"
                onClick={() => setReportsVisible((v) => !v)}
              >
                {reportsVisible ? 'UKRYJ' : 'POKAŻ'}
              </button>
            </div>
            {reportsVisible && (
              <ul className="ycard__dossier-list">
                {[...scientistReports]
                  .sort((a, b) => (b.nightDay ?? 0) - (a.nightDay ?? 0))
                  .map((rep) => (
                    <li
                      key={`${rep.nightDay}-${rep.targetPlayerId}`}
                      className={`ycard__dossier-item${rep.isTraitor ? ' ycard__dossier-item--danger' : ' ycard__dossier-item--ok'}`}
                    >
                      <div className="ycard__dossier-row">
                        <span className="ycard__dossier-target">
                          NOC {rep.nightDay}: <strong>{rep.targetNickname}</strong>
                        </span>
                        <span className="ycard__dossier-badge">
                          {rep.verdictPl || (rep.isTraitor ? 'ZAGROŻENIE: ZDRAJCA' : 'CZYSTY: NIEWINNY')}
                        </span>
                      </div>
                      {rep.discoveredHiddenTrait && (
                        <p className="ycard__dossier-trait">
                          Odkryta ukryta cecha [{rep.discoveredHiddenTrait.categoryNamePl}]:{' '}
                          <strong>{rep.discoveredHiddenTrait.value}</strong>
                        </p>
                      )}
                    </li>
                  ))}
              </ul>
            )}
          </section>
        )}

      {tab === 'card' &&
        card.phase !== 'NightActions' &&
        (card.role === 'Doctor' || card.role === 'Traitor') &&
        privateRoleResults.length > 0 && (() => {
          const latest = privateRoleResults[privateRoleResults.length - 1]
          return (
            <section
              className={`ycard__private-report ycard__private-report--${latest.tone || 'ok'}`}
              role="status"
              aria-live="polite"
            >
              <div className="ycard__dossier-head">
                <p className="ycard__private-title">{latest.titlePl || 'RAPORT NOCNY'}</p>
                <button
                  type="button"
                  className="ycard__dossier-toggle"
                  onClick={() => setReportsVisible((v) => !v)}
                >
                  {reportsVisible ? 'UKRYJ' : 'POKAŻ'}
                </button>
              </div>
              {reportsVisible && <p className="ycard__private-text">{latest.messagePl}</p>}
            </section>
          )
        })()}

      {tab === 'card' && (
      <>
      <section className="ycard__role" aria-label="Twoja rola">
        <span className="ycard__role-icon">
          <Icon name="eye-off" size={26} />
        </span>
        <div className="ycard__role-text">
          <p className="ycard__role-kicker">TWOJA ROLA</p>
          <p className="ycard__role-name">{role.label}</p>
          <p className="ycard__role-hint">Nikomu nie pokazuj tego ekranu.</p>
        </div>
      </section>

      <section className="ycard__traits" aria-labelledby="ycard-traits-title">
        <div className="ycard__traits-head">
          <h2 id="ycard-traits-title" className="ycard__traits-title">
            TWOJA KARTA
          </h2>
          <span className="ycard__traits-count">
            ZNANE: {known} / {card.traits.length}
          </span>
        </div>

        {revealError && (
          <p className="ycard__reveal-error" role="alert">
            {revealError}
          </p>
        )}

        <ul className="ycard__grid">
          {card.traits.map((trait) => (
            <TraitTile
              key={trait.category}
              trait={trait}
              isSelected={selectedTrait?.category === trait.category}
              disabled={revealing}
              disabledReason={disabledReason}
              onSelect={handleSelectTrait}
            />
          ))}
        </ul>

        {card.phase !== 'Ended' && (
          <p className="ycard__note">
            <Icon name="eye-off" size={14} />
            Dotknij ukrytej cechy i potwierdź, aby ujawnić ją na ekranie głównym.
          </p>
        )}
      </section>

      </>
      )}

      {tab === 'card' && selectedTrait && (
        <div className="ycard__reveal-bar" role="region" aria-label="Potwierdzenie odsłonięcia karty">
          <p className="ycard__reveal-summary">
            <span className="ycard__reveal-kicker">WYBRANA CECHA ({selectedMeta?.label}):</span>{' '}
            <strong>{selectedTrait.value}</strong>
          </p>
          <div className="ycard__reveal-actions">
            <button
              type="button"
              className="ycard__cancel-btn"
              onClick={() => setSelectedTraitCategory(null)}
              disabled={revealing}
            >
              ANULUJ
            </button>
            <button
              type="button"
              className="ycard__reveal-btn"
              onClick={handleConfirmReveal}
              disabled={revealing}
            >
              <Icon name="eye" size={16} />
              {revealing ? 'ODSŁANIANIE…' : 'ODSŁOŃ WSZYSTKIM'}
            </button>
          </div>
        </div>
      )}
    </main>
  )
}
