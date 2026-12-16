/* eslint-disable react-refresh/only-export-components */
import { createContext, useCallback, useContext, useEffect, useMemo, useReducer, useRef, useState } from 'react'
import * as signalR from '@microsoft/signalr'
import * as serverApi from '../api/hostGame.js'
import {
  clearStoredHostRoomCode,
  loadStoredHostRoomCode,
  saveStoredHostRoomCode,
} from '../api/playerSession.js'
import { DEMO_MODE, createDemoConnection, demoApi } from './demoServer.js'
import {
  MOCK_GAME,
  buildEmptyTraits,
  createPlayer,
  mapGameResult,
  mapNightResolutionToReport,
  mapServerEvent,
  mapServerPhase,
  normalizeTraitKey,
} from './gameData.js'

const API_URL = import.meta.env.VITE_API_URL || 'https://localhost:7110'

// Zaślepka serwera wyłącznie na żądanie (/?host&demo); domyślnie /?host łączy się z prawdziwym backendem.
const IS_DEMO = import.meta.env.DEV && DEMO_MODE
const api = IS_DEMO ? demoApi : serverApi

const GameContext = createContext(null)

const activeIds = (players) => players.filter((p) => p.status === 'aktywny').map((p) => p.id)

function shuffleArray(items) {
  const arr = [...items]
  for (let i = arr.length - 1; i > 0; i--) {
    const j = Math.floor(Math.random() * (i + 1))
    ;[arr[i], arr[j]] = [arr[j], arr[i]]
  }
  return arr
}

function mergeServerCardsIntoPlayers(basePlayers, serverPlayersCards) {
  const cardsByPlayerId = new Map(
    (serverPlayersCards || []).map((entry) => [String(entry.id).toLowerCase(), entry.cards || []])
  )

  return basePlayers.map((player) => {
    const cards = cardsByPlayerId.get(String(player.id).toLowerCase())
    if (!cards || cards.length === 0) return player

    const nextTraits = { ...buildEmptyTraits(), ...player.traits }
    let latestCategory = player.lastRevealed

    for (const c of cards) {
      const key = normalizeTraitKey(c.category)
      if (!key) continue
      if (c.isRevealed) {
        nextTraits[key] = {
          revealed: true,
          value: c.value,
          note: c.description ?? null,
          revealedOnDay: c.revealedOnDay ?? null,
        }
        latestCategory = key
      } else {
        nextTraits[key] = { revealed: false }
      }
    }

    return {
      ...player,
      traits: nextTraits,
      lastRevealed: latestCategory,
    }
  })
}

function reducer(state, action) {
  switch (action.type) {
    case 'SYNC':
      return { ...state, ...action.payload }

    case 'ROOM_CREATED': {
      const { room, qrCodeBase64, joinUrl } = action.payload
      return {
        ...state,
        room: {
          id: room.id,
          code: room.code,
          qrCodeBase64,
          joinUrl,
        },
        bunker: {
          ...state.bunker,
          seats: room.bunkerCapacity ?? state.bunker.seats,
        },
        lobbyPlayers: room.players || [],
      }
    }

    case 'CONN_STATUS':
      return { ...state, connStatus: action.status }

    case 'LOBBY_PLAYER_JOINED': {
      const newPlayer = action.player
      if (!newPlayer) return state
      const newIdLower = String(newPlayer.id).toLowerCase()
      if (state.lobbyPlayers.some((p) => String(p.id).toLowerCase() === newIdLower)) {
        return {
          ...state,
          lobbyPlayers: state.lobbyPlayers.map((p) =>
            String(p.id).toLowerCase() === newIdLower ? { ...p, isOnline: true } : p
          ),
          players: state.players.map((p) =>
            String(p.id).toLowerCase() === newIdLower ? { ...p, isOnline: true } : p
          ),
        }
      }
      return {
        ...state,
        lobbyPlayers: [...state.lobbyPlayers, newPlayer],
      }
    }

    // Task 36: Aktualizacja statusu połączenia graczy (online / rozłączony) oraz opuszczenia poczekalni
    case 'PLAYER_CONNECTION_CHANGED': {
      const { playerId, isOnline } = action.payload || {}
      if (!playerId) return state
      const idLower = String(playerId).toLowerCase()
      return {
        ...state,
        lobbyPlayers: state.lobbyPlayers.map((p) =>
          String(p.id).toLowerCase() === idLower ? { ...p, isOnline: Boolean(isOnline) } : p
        ),
        players: state.players.map((p) =>
          String(p.id).toLowerCase() === idLower ? { ...p, isOnline: Boolean(isOnline) } : p
        ),
      }
    }

    case 'LOBBY_PLAYER_LEFT': {
      const { playerId } = action.payload || {}
      if (!playerId) return state
      const idLower = String(playerId).toLowerCase()
      return {
        ...state,
        lobbyPlayers: state.lobbyPlayers.filter((p) => String(p.id).toLowerCase() !== idLower),
      }
    }

    // Task 36: Pełne przywrócenie sesji Hosta (TV) po odświeżeniu przeglądarki F5
    case 'HOST_SESSION_RESTORED': {
      const snap = action.payload
      if (!snap?.room) return state

      const room = snap.room
      const serverPhase = mapServerPhase(snap.currentPhase ?? room.currentPhase)
      const timerDto = snap.timer
      const silencedSet = new Set(
        (snap.silencedPlayers || []).map((s) => String(s.playerId).toLowerCase())
      )

      const basePlayers = (room.players || []).map((p) => ({
        ...createPlayer(p),
        muted: silencedSet.has(String(p.id).toLowerCase()),
      }))
      const hydratedPlayers = mergeServerCardsIntoPlayers(basePlayers, snap.publicCards || [])

      const hasActiveMorning =
        Boolean(snap.morningReport?.awaitingHostAck) &&
        (serverPhase === 'day' || serverPhase === 'vote')

      const uiPhase = hasActiveMorning ? 'morning' : serverPhase
      const ns = snap.nightStatus

      return {
        ...state,
        phase: uiPhase,
        pendingAfterMorningPhase: hasActiveMorning ? serverPhase : 'day',
        room: {
          id: room.id,
          code: room.code,
          qrCodeBase64: snap.qrCodeBase64,
          joinUrl: snap.joinUrl,
        },
        day: snap.currentDay ?? room.currentDay ?? 1,
        totalDays: snap.maxDays ?? room.maxDays ?? state.totalDays,
        daysProgress: timerDto?.days ?? state.daysProgress,
        dayProgressPercent: timerDto?.dayProgressPercent ?? state.dayProgressPercent,
        settings: {
          ...state.settings,
          dayMinutes: room.dayDurationMinutes ?? state.settings.dayMinutes,
          nightSeconds: room.nightDurationSeconds ?? state.settings.nightSeconds,
          voteSeconds: room.votingDurationSeconds ?? state.settings.voteSeconds,
          days: room.maxDays ?? state.settings.days,
          maxPlayers: room.maxPlayers ?? state.settings.maxPlayers,
          revealOrder: room.isRandomRevealOrder ? 'random' : 'order',
        },
        bunker: {
          ...state.bunker,
          seats: room.bunkerCapacity ?? state.bunker.seats,
        },
        lobbyPlayers: room.players || [],
        players: serverPhase === 'lobby' ? [] : hydratedPlayers,
        debate: {
          speakerId: hydratedPlayers[0]?.id ?? null,
          spoken: [],
        },
        night:
          serverPhase === 'night'
            ? {
                number: snap.currentDay ?? 1,
                ready: ns?.readyPhonesCount ?? ns?.submittedActionsCount ?? 0,
                total: ns?.totalPlayersCount || hydratedPlayers.length,
                submittedActionsCount: ns?.submittedActionsCount ?? 0,
                expectedActionsCount: ns?.expectedActionsCount ?? 0,
              }
            : null,
        report: snap.morningReport
          ? mapNightResolutionToReport(
              snap.morningReport,
              hydratedPlayers.length,
              serverPhase,
              snap.morningReport.nextDay ?? snap.currentDay ?? 1
            )
          : null,
        timer: timerDto
          ? {
              total: timerDto.totalSeconds,
              remaining: timerDto.remainingSeconds,
              running: Boolean(timerDto.isRunning),
              paused: Boolean(timerDto.isPaused),
            }
          : state.timer,
        events: Array.isArray(snap.events) ? snap.events.map(mapServerEvent) : state.events,
      }
    }

    case 'GAME_START_PENDING':
      return { ...state, startingGame: true, startError: '' }

    case 'GAME_START_FAILED':
      return { ...state, startingGame: false, startError: action.error || 'Błąd startu gry.' }

    case 'GAME_STARTED': {
      const { settings, players, bunkerSeats, timerDto, events } = action.payload
      const orderedForQueue =
        settings?.revealOrder === 'random' ? shuffleArray(players) : players

      return {
        ...state,
        startingGame: false,
        startError: '',
        phase: timerDto ? mapServerPhase(timerDto.currentPhase) : 'day',
        day: timerDto?.currentDay ?? 1,
        totalDays: timerDto?.maxDays ?? settings?.days ?? state.totalDays,
        daysProgress: timerDto?.days ?? [],
        dayProgressPercent: timerDto?.dayProgressPercent ?? 0,
        settings: { ...state.settings, ...settings },
        bunker: {
          ...state.bunker,
          seats: bunkerSeats ?? state.bunker.seats,
        },
        players: orderedForQueue,
        debate: {
          speakerId: orderedForQueue[0]?.id ?? null,
          spoken: [],
        },
        night: null,
        report: null,
        pendingAfterMorningPhase: 'day',
        timer: timerDto
          ? {
              total: timerDto.totalSeconds,
              remaining: timerDto.remainingSeconds,
              running: timerDto.isRunning,
              paused: timerDto.isPaused,
            }
          : {
              total: (settings?.dayMinutes ?? 5) * 60,
              remaining: (settings?.dayMinutes ?? 5) * 60,
              running: true,
              paused: false,
            },
        events: events ?? state.events,
      }
    }

    case 'TIMER_UPDATED': {
      const dto = action.payload
      if (!dto) return state
      const mappedPhase = mapServerPhase(dto.currentPhase)
      const nextPhase =
        state.phase === 'lobby'
          ? 'lobby'
          : state.phase === 'morning' && mappedPhase !== 'night' && mappedPhase !== 'ended'
            ? 'morning'
            : mappedPhase

      return {
        ...state,
        phase: nextPhase,
        day: dto.currentDay ?? state.day,
        totalDays: dto.maxDays ?? state.totalDays,
        daysProgress: dto.days ?? state.daysProgress,
        dayProgressPercent:
          typeof dto.dayProgressPercent === 'number'
            ? dto.dayProgressPercent
            : state.dayProgressPercent,
        timer: {
          total: dto.totalSeconds ?? state.timer.total,
          remaining: dto.remainingSeconds ?? state.timer.remaining,
          running: Boolean(dto.isRunning),
          paused: Boolean(dto.isPaused),
        },
      }
    }

    case 'PHASE_CHANGED': {
      const dto = action.payload
      if (!dto) return state
      const timerDto = dto.timer
      const nextServerPhase = mapServerPhase(dto.currentPhase)
      const nextDay = dto.currentDay ?? timerDto?.currentDay ?? state.day
      const isNewDay = nextDay !== state.day && nextServerPhase === 'day'
      const order = activeIds(state.players)
      const shouldClearSilence =
        dto.currentPhase === 'NightActions' ||
        dto.currentPhase === 'FinalVoting' ||
        dto.currentPhase === 'Ended'

      let nextPlayers = state.players
      if (Array.isArray(dto.silencedPlayers)) {
        const silencedSet = new Set(
          dto.silencedPlayers.map((s) => String(s.playerId).toLowerCase())
        )
        nextPlayers = state.players.map((p) => ({
          ...p,
          muted: shouldClearSilence ? false : silencedSet.has(String(p.id).toLowerCase()),
        }))
      } else if (shouldClearSilence) {
        nextPlayers = state.players.map((p) => ({ ...p, muted: false }))
      }

      const leavingNight =
        dto.previousPhase === 'NightActions' ||
        state.phase === 'night' ||
        Boolean(dto.morningReport) ||
        Boolean(dto.nightResolution)

      let nextUiPhase = nextServerPhase
      let nextNight = state.night
      let nextReport
      let nextPendingPhase = state.pendingAfterMorningPhase

      if (nextServerPhase === 'night') {
        nextNight = {
          number: nextDay,
          ready: 0,
          total: activeIds(nextPlayers).length,
          submittedActionsCount: 0,
          expectedActionsCount: 0,
        }
        nextReport = null
      } else if (leavingNight && (nextServerPhase === 'day' || nextServerPhase === 'vote')) {
        const sourceReport =
          dto.morningReport ??
          dto.nightResolution?.morningReport ??
          dto.nightResolution ?? {
            nightDay: state.night?.number ?? Math.max(1, nextDay - 1),
            effectiveOnDay: nextDay,
          }
        nextReport = mapNightResolutionToReport(
          sourceReport,
          nextPlayers.length,
          nextServerPhase,
          nextDay
        )
        nextUiPhase = 'morning'
        nextPendingPhase = nextServerPhase
        if (nextNight) {
          nextNight = { ...nextNight, ready: nextNight.total }
        }
      } else {
        nextNight = null
        nextReport = null
      }

      return {
        ...state,
        phase: nextUiPhase,
        day: nextDay,
        totalDays: dto.maxDays ?? timerDto?.maxDays ?? state.totalDays,
        daysProgress: timerDto?.days ?? state.daysProgress,
        dayProgressPercent:
          typeof timerDto?.dayProgressPercent === 'number'
            ? timerDto.dayProgressPercent
            : state.dayProgressPercent,
        players: nextPlayers,
        night: nextNight,
        report: nextReport,
        pendingAfterMorningPhase: nextPendingPhase,
        gameResult: nextServerPhase === 'ended' ? mapGameResult(dto) : null,
        debate: isNewDay
          ? { speakerId: order[0] ?? state.debate.speakerId, spoken: [] }
          : state.debate,
        timer: timerDto
          ? {
              total: timerDto.totalSeconds ?? state.timer.total,
              remaining: timerDto.remainingSeconds ?? state.timer.remaining,
              running: Boolean(timerDto.isRunning),
              paused: Boolean(timerDto.isPaused),
            }
          : state.timer,
      }
    }

    // Task 30: Żywa aktualizacja licznika gotowych telefonów w fazie Nocy przez SignalR
    case 'NIGHT_PROGRESS_UPDATED': {
      const dto = action.payload
      if (!dto) return state
      const defaultTotal = activeIds(state.players).length
      const total =
        typeof dto.totalPlayersCount === 'number' && dto.totalPlayersCount > 0
          ? dto.totalPlayersCount
          : state.night?.total || defaultTotal
      const ready =
        typeof dto.readyPhonesCount === 'number'
          ? dto.readyPhonesCount
          : dto.submittedActionsCount ?? state.night?.ready ?? 0

      return {
        ...state,
        night: {
          number: dto.nightDay ?? state.night?.number ?? state.day,
          ready: Math.min(total, ready),
          total,
          submittedActionsCount: dto.submittedActionsCount ?? state.night?.submittedActionsCount ?? 0,
          expectedActionsCount: dto.expectedActionsCount ?? state.night?.expectedActionsCount ?? 0,
        },
      }
    }

    // Task 30: Odbiór „Raportu Porannego” z SignalR (MorningReportReady / NightResolved / NightStatusSynced)
    case 'MORNING_REPORT_READY': {
      const dto = action.payload
      if (!dto || state.phase === 'lobby' || state.phase === 'ended') return state

      const nextServerPhase = mapServerPhase(dto.nextPhase ?? 'DayDiscussion')
      const mappedReport = mapNightResolutionToReport(
        dto,
        state.players.length,
        nextServerPhase,
        dto.nextDay ?? state.day
      )
      if (!mappedReport) return state

      const shouldOpenMorning = dto.awaitingHostAck !== false
      const hitVictimLower =
        mappedReport.sabotage === 'hit' && mappedReport.victimId
          ? String(mappedReport.victimId).toLowerCase()
          : null

      const nextPlayers = state.players.map((p) => ({
        ...p,
        muted: hitVictimLower ? String(p.id).toLowerCase() === hitVictimLower : false,
      }))

      return {
        ...state,
        phase: shouldOpenMorning ? 'morning' : state.phase,
        report: mappedReport,
        pendingAfterMorningPhase: nextServerPhase,
        players: nextPlayers,
        night: state.night ? { ...state.night, ready: state.night.total } : null,
      }
    }

    case 'MORNING_DISMISSED': {
      const dto = action.payload
      const targetPhase = dto?.currentPhase
        ? mapServerPhase(dto.currentPhase)
        : state.pendingAfterMorningPhase || 'day'
      const timerDto = dto?.timer

      return {
        ...state,
        phase: state.phase === 'morning' ? targetPhase : state.phase,
        timer: timerDto
          ? {
              total: timerDto.totalSeconds ?? state.timer.total,
              remaining: timerDto.remainingSeconds ?? state.timer.remaining,
              running: Boolean(timerDto.isRunning),
              paused: Boolean(timerDto.isPaused),
            }
          : state.timer,
      }
    }

    case 'NIGHT_STATUS_SYNCED': {
      const dto = action.payload
      if (!dto || state.phase === 'lobby') return state

      let nextState = state
      if (dto.isNightActive) {
        const total = dto.totalPlayersCount || activeIds(state.players).length
        const ready =
          typeof dto.readyPhonesCount === 'number'
            ? dto.readyPhonesCount
            : dto.submittedActionsCount ?? 0
        nextState = {
          ...nextState,
          phase: 'night',
          night: {
            number: dto.currentDay ?? state.day,
            ready: Math.min(total, ready),
            total,
            submittedActionsCount: dto.submittedActionsCount ?? 0,
            expectedActionsCount: dto.expectedActionsCount ?? 0,
          },
        }
      } else if (dto.morningReport?.awaitingHostAck) {
        const nextServerPhase = mapServerPhase(dto.morningReport.nextPhase ?? dto.currentPhase)
        nextState = {
          ...nextState,
          phase: 'morning',
          pendingAfterMorningPhase: nextServerPhase,
          report: mapNightResolutionToReport(
            dto.morningReport,
            state.players.length,
            nextServerPhase,
            dto.morningReport.nextDay ?? state.day
          ),
        }
      }

      return nextState
    }

    case 'SILENCED_PLAYERS_UPDATED': {
      const list = Array.isArray(action.silencedPlayers) ? action.silencedPlayers : []
      const silencedSet = new Set(list.map((s) => String(s.playerId).toLowerCase()))
      return {
        ...state,
        players: state.players.map((p) => ({
          ...p,
          muted: silencedSet.has(String(p.id).toLowerCase()),
        })),
      }
    }

    case 'DAY_PROGRESS_UPDATED': {
      const dto = action.payload
      if (!dto) return state
      const nextDay = dto.currentDay ?? state.day
      const isNewDay = nextDay !== state.day
      const order = activeIds(state.players)
      const mappedPhase = mapServerPhase(dto.currentPhase)
      const keepMorning =
        state.phase === 'morning' && mappedPhase !== 'night' && mappedPhase !== 'ended'

      return {
        ...state,
        phase: state.phase === 'lobby' ? 'lobby' : keepMorning ? 'morning' : mappedPhase,
        day: nextDay,
        totalDays: dto.maxDays ?? state.totalDays,
        daysProgress: dto.days ?? state.daysProgress,
        dayProgressPercent:
          typeof dto.dayProgressPercent === 'number'
            ? dto.dayProgressPercent
            : state.dayProgressPercent,
        debate: isNewDay
          ? { speakerId: order[0] ?? state.debate.speakerId, spoken: [] }
          : state.debate,
      }
    }

    case 'EVENT_ADDED': {
      const mapped = action.event
      if (!mapped) return state
      if (state.events.some((e) => e.id === mapped.id)) return state
      return {
        ...state,
        events: [mapped, ...state.events].slice(0, 100),
      }
    }

    case 'EVENTS_LOADED':
      return { ...state, events: action.events || [] }

    case 'CARD_REVEALED': {
      const { playerId, card } = action.payload || {}
      if (!playerId || !card) return state
      const categoryKey = normalizeTraitKey(card.category)
      if (!categoryKey) return state

      const updatedPlayers = state.players.map((p) => {
        if (String(p.id).toLowerCase() !== String(playerId).toLowerCase()) return p
        return {
          ...p,
          lastRevealed: categoryKey,
          traits: {
            ...p.traits,
            [categoryKey]: {
              revealed: true,
              value: card.value,
              note: card.description ?? null,
              revealedOnDay: card.revealedOnDay ?? state.day,
            },
          },
        }
      })

      return {
        ...state,
        players: updatedPlayers,
      }
    }

    case 'NEXT_SPEAKER': {
      const order = activeIds(state.players)
      if (order.length === 0) return state
      const done = [...new Set([...state.debate.spoken, state.debate.speakerId].filter(Boolean))]
      const next = order.find((id) => !done.includes(id))
      return {
        ...state,
        debate: next
          ? { speakerId: next, spoken: done }
          : { speakerId: order[0], spoken: [] },
      }
    }

    case 'SELECT_SPEAKER': {
      if (!action.playerId) return state
      return {
        ...state,
        debate: { ...state.debate, speakerId: action.playerId },
      }
    }

    case 'SET_PHASE':
      return { ...state, phase: action.phase, timer: { ...state.timer, running: false } }

    // Task 39: „Restart gry” – czysty stan startowy (lobby), ale z ustawieniami ostatniej gry.
    case 'GAME_RESET':
      return { ...action.initialState, phase: 'lobby', settings: state.settings }

    default:
      return state
  }
}

export function GameProvider({ children, initialPhase = 'lobby', initialState = MOCK_GAME }) {
  const [state, dispatch] = useReducer(reducer, initialState, (init) => ({
    ...init,
    phase: initialPhase,
  }))

  // Każdy „Restart gry” podbija numer sesji: efekt SignalR zamyka stare połączenie
  // (cleanup) i zakłada nowy pokój na serwerze.
  const [session, setSession] = useState(0)
  const roomCodeRef = useRef(state.room?.code)
  const phaseRef = useRef(state.phase)

  useEffect(() => {
    roomCodeRef.current = state.room?.code
    phaseRef.current = state.phase
  }, [state.room?.code, state.phase])

  // Inicjalizacja pokoju na serwerze i połączenia SignalR (Task 7, 10, 16, 19, 20, 23, 25, 28, 30, 39)
  useEffect(() => {
    let cancelled = false
    let connection = null

    async function initHost() {
      try {
        dispatch({ type: 'CONN_STATUS', status: 'connecting' })

        let code = null
        let restored = false
        const storedHostCode = !IS_DEMO ? loadStoredHostRoomCode() : null

        if (storedHostCode && typeof serverApi.getHostSessionSnapshot === 'function') {
          try {
            const snap = await serverApi.getHostSessionSnapshot(
              storedHostCode,
              window.location.origin
            )
            if (cancelled) return
            dispatch({ type: 'HOST_SESSION_RESTORED', payload: snap })
            code = snap.room.code
            restored = true
          } catch (restoreErr) {
            if (restoreErr?.notFound) {
              clearStoredHostRoomCode()
            }
          }
        }

        if (!restored) {
          const data = await api.createHostRoom(window.location.origin)
          if (cancelled) return
          dispatch({ type: 'ROOM_CREATED', payload: data })
          code = data.room.code
          if (!IS_DEMO) {
            saveStoredHostRoomCode(code)
          }
        }

        connection = IS_DEMO
          ? createDemoConnection()
          : new signalR.HubConnectionBuilder()
              .withUrl(`${API_URL}/hubs/game`)
              .withAutomaticReconnect()
              .build()

        connection.on('PlayerJoined', (newPlayer) => {
          if (!cancelled) {
            dispatch({ type: 'LOBBY_PLAYER_JOINED', player: newPlayer })
          }
        })

        // Task 36: Śledzenie rozłączeń i powrotów graczy na żywo przez SignalR
        connection.on('PlayerConnectionChanged', (connPayload) => {
          if (!cancelled && connPayload) {
            dispatch({ type: 'PLAYER_CONNECTION_CHANGED', payload: connPayload })
          }
        })

        connection.on('PlayerLeft', (leftPayload) => {
          if (!cancelled && leftPayload) {
            dispatch({ type: 'LOBBY_PLAYER_LEFT', payload: leftPayload })
          }
        })

        connection.on('GameEventCreated', (eventDto) => {
          if (!cancelled && eventDto) {
            dispatch({ type: 'EVENT_ADDED', event: mapServerEvent(eventDto) })
          }
        })

        connection.on('TimerUpdated', (timerDto) => {
          if (!cancelled && timerDto) {
            dispatch({ type: 'TIMER_UPDATED', payload: timerDto })
          }
        })

        connection.on('DayProgressUpdated', (progressDto) => {
          if (!cancelled && progressDto) {
            dispatch({ type: 'DAY_PROGRESS_UPDATED', payload: progressDto })
          }
        })

        connection.on('PhaseChanged', (phaseResult) => {
          if (!cancelled && phaseResult) {
            dispatch({ type: 'PHASE_CHANGED', payload: phaseResult })
          }
        })

        connection.on('CardRevealed', (revealPayload) => {
          if (!cancelled && revealPayload) {
            dispatch({ type: 'CARD_REVEALED', payload: revealPayload })
          }
        })

        connection.on('SilencedPlayersUpdated', (payload) => {
          if (!cancelled && payload) {
            dispatch({
              type: 'SILENCED_PLAYERS_UPDATED',
              silencedPlayers: payload.silencedPlayers || [],
            })
          }
        })

        // Task 30: Synchronizacja fazy Nocy i „Raportu Porannego” przez SignalR
        connection.on('NightProgressUpdated', (progressDto) => {
          if (!cancelled && progressDto) {
            dispatch({ type: 'NIGHT_PROGRESS_UPDATED', payload: progressDto })
          }
        })

        connection.on('MorningReportReady', (reportDto) => {
          if (!cancelled && reportDto) {
            dispatch({ type: 'MORNING_REPORT_READY', payload: reportDto })
          }
        })

        connection.on('NightResolved', (resolutionDto) => {
          if (!cancelled && resolutionDto?.morningReport) {
            dispatch({ type: 'MORNING_REPORT_READY', payload: resolutionDto.morningReport })
          }
        })

        connection.on('MorningReportDismissed', (ackDto) => {
          if (!cancelled) {
            dispatch({ type: 'MORNING_DISMISSED', payload: ackDto })
          }
        })

        connection.on('NightStatusSynced', (nightStatusDto) => {
          if (!cancelled && nightStatusDto) {
            dispatch({ type: 'NIGHT_STATUS_SYNCED', payload: nightStatusDto })
          }
        })

        connection.onreconnecting(() => {
          if (!cancelled) dispatch({ type: 'CONN_STATUS', status: 'connecting' })
        })

        connection.onreconnected(async () => {
          if (cancelled) return
          dispatch({ type: 'CONN_STATUS', status: 'stable' })
          try {
            await connection.invoke('JoinRoomGroup', code)
            if (phaseRef.current !== 'lobby') {
              await Promise.all([
                connection.invoke('SyncSilenceStatus', code).catch(() => null),
                connection.invoke('SyncNightStatus', code, null).catch(() => null),
              ])
              const [timerDto, rawEvents] = await Promise.all([
                api.getRoomTimer(code).catch(() => null),
                api.getRoomEvents(code, 50).catch(() => null),
              ])
              if (timerDto) dispatch({ type: 'TIMER_UPDATED', payload: timerDto })
              if (rawEvents) dispatch({ type: 'EVENTS_LOADED', events: rawEvents.map(mapServerEvent) })
            }
          } catch (err) {
            console.error('Błąd resynchronizacji SignalR Hosta:', err)
          }
        })

        connection.onclose(() => {
          if (!cancelled) dispatch({ type: 'CONN_STATUS', status: 'lost' })
        })

        await connection.start()
        await connection.invoke('JoinRoomGroup', code)
        if (!cancelled) {
          dispatch({ type: 'CONN_STATUS', status: 'stable' })
        }

        if (!restored) {
          const initialEvents = await api.getRoomEvents(code, 30).catch(() => [])
          if (!cancelled && Array.isArray(initialEvents)) {
            dispatch({ type: 'EVENTS_LOADED', events: initialEvents.map(mapServerEvent) })
          }
        }
      } catch (err) {
        console.error('Błąd inicjalizacji Hosta:', err)
        if (!cancelled) dispatch({ type: 'CONN_STATUS', status: 'lost' })
      }
    }

    initHost()

    return () => {
      cancelled = true
      if (connection) {
        connection.stop()
      }
    }
  }, [session])

  const startGame = useCallback(async ({ settings, players: passedPlayers } = {}) => {
    const code = roomCodeRef.current
    if (!code || code === '....') return

    dispatch({ type: 'GAME_START_PENDING' })
    try {
      const updatedRoom = await api.updateRoomSettings(code, settings)
      await api.assignRoomCards(code)
      const rolesData = await api.assignRoomRoles(code)

      const [publicCards, rawEvents, fallbackTimer] = await Promise.all([
        api.getRoomPublicCards(code).catch(() => []),
        api.getRoomEvents(code, 50).catch(() => []),
        rolesData?.timer ? Promise.resolve(rolesData.timer) : api.getRoomTimer(code).catch(() => null),
      ])

      const sourcePlayers =
        Array.isArray(passedPlayers) && passedPlayers.length > 0
          ? passedPlayers
          : updatedRoom?.players || []

      const initialPlayers = mergeServerCardsIntoPlayers(
        sourcePlayers.map(createPlayer),
        publicCards
      )

      dispatch({
        type: 'GAME_STARTED',
        payload: {
          settings,
          players: initialPlayers,
          bunkerSeats: updatedRoom?.bunkerCapacity,
          timerDto: fallbackTimer,
          events: Array.isArray(rawEvents) ? rawEvents.map(mapServerEvent) : [],
        },
      })
    } catch (err) {
      console.error('Błąd startu gry:', err)
      dispatch({ type: 'GAME_START_FAILED', error: err.message })
    }
  }, [])

  const toggleTimer = useCallback(async () => {
    const code = roomCodeRef.current
    if (!code || code === '....') return
    try {
      const dto = state.timer.running
        ? await api.pauseRoomTimer(code)
        : state.timer.paused
          ? await api.resumeRoomTimer(code)
          : await api.startRoomTimer(code)
      dispatch({ type: 'TIMER_UPDATED', payload: dto })
    } catch (err) {
      console.error('Błąd przełączania zegara:', err)
    }
  }, [state.timer.running, state.timer.paused])

  const resetTimer = useCallback(async () => {
    const code = roomCodeRef.current
    if (!code || code === '....') return
    try {
      const dto = await api.resetRoomTimer(code)
      dispatch({ type: 'TIMER_UPDATED', payload: dto })
    } catch (err) {
      console.error('Błąd resetu zegara:', err)
    }
  }, [])

  const advanceNextDay = useCallback(async () => {
    const code = roomCodeRef.current
    if (!code || code === '....') return
    try {
      const dto = await api.advanceRoomNextDay(code)
      dispatch({ type: 'DAY_PROGRESS_UPDATED', payload: dto })
      dispatch({ type: 'TIMER_UPDATED', payload: dto })
    } catch (err) {
      console.error('Błąd przejścia do następnego dnia:', err)
    }
  }, [])

  const advanceNextPhase = useCallback(async () => {
    const code = roomCodeRef.current
    if (!code || code === '....') return
    try {
      const result = await api.advanceRoomNextPhase(code)
      dispatch({ type: 'PHASE_CHANGED', payload: result })
    } catch (err) {
      console.error('Błąd przejścia do następnej fazy:', err)
    }
  }, [])

  const startNight = useCallback(async () => {
    const code = roomCodeRef.current
    if (!code || code === '....') return
    try {
      const result = await api.startNightPhase(code)
      dispatch({ type: 'PHASE_CHANGED', payload: result })
    } catch (err) {
      console.error('Błąd przejścia do fazy nocy:', err)
    }
  }, [])

  const endNight = useCallback(async () => {
    const code = roomCodeRef.current
    if (!code || code === '....') return
    try {
      const result = await api.resolveNightPhase(code)
      dispatch({ type: 'PHASE_CHANGED', payload: result })
    } catch (err) {
      console.error('Błąd zakończenia nocy:', err)
    }
  }, [])

  const startDay = useCallback(async () => {
    const code = roomCodeRef.current
    if (!code || code === '....') {
      dispatch({ type: 'MORNING_DISMISSED' })
      return
    }
    try {
      const ack = await api.acknowledgeMorningReport(code)
      dispatch({ type: 'MORNING_DISMISSED', payload: ack })
    } catch (err) {
      console.error('Błąd zamknięcia raportu porannego:', err)
      dispatch({ type: 'MORNING_DISMISSED' })
    }
  }, [])

  const startVoting = useCallback(async () => {
    const code = roomCodeRef.current
    if (!code || code === '....') return
    try {
      const result = await api.startVotingPhase(code)
      dispatch({ type: 'PHASE_CHANGED', payload: result })
    } catch (err) {
      console.error('Błąd rozpoczęcia głosowania finałowego:', err)
    }
  }, [])

  const endGame = useCallback(async () => {
    const code = roomCodeRef.current
    if (!code || code === '....') return
    try {
      const result = await api.endGamePhase(code)
      dispatch({ type: 'PHASE_CHANGED', payload: result })
    } catch (err) {
      console.error('Błąd zakończenia gry:', err)
    }
  }, [])

  // Task 39: Restart gry. Backend nie ma jeszcze endpointu „zagraj ponownie” w tym samym pokoju,
  // dlatego host zatrzymuje zegar starego pokoju (żeby serwer nie przełączał już jego faz)
  // i zakłada nowy pokój; gracze dołączają ponownie przez nowy kod / QR.
  const restartGame = useCallback(async () => {
    const code = roomCodeRef.current
    const phaseBefore = phaseRef.current
    roomCodeRef.current = undefined
    clearStoredHostRoomCode()
    if (code && code !== '....' && phaseBefore !== 'lobby' && phaseBefore !== 'ended') {
      await api.pauseRoomTimer(code).catch((err) => console.warn('Nie udało się zatrzymać zegara starego pokoju:', err))
    }
    dispatch({ type: 'GAME_RESET', initialState })
    setSession((n) => n + 1)
  }, [initialState])

  const value = useMemo(() => {
    const { players } = state
    return {
      ...state,
      speaker: players.find((p) => p.id === state.debate.speakerId) ?? players[0] ?? null,
      counts: {
        inGame: players.filter((p) => p.status === 'aktywny').length,
        muted: players.filter((p) => p.status === 'aktywny' && p.muted).length,
        exiled: players.filter((p) => p.status === 'wygnany').length,
      },
      syncState: (payload) => dispatch({ type: 'SYNC', payload }),
      startGame,
      toggleTimer,
      resetTimer,
      advanceNextDay,
      advanceNextPhase,
      nextSpeaker: () => dispatch({ type: 'NEXT_SPEAKER' }),
      selectSpeaker: (playerId) => dispatch({ type: 'SELECT_SPEAKER', playerId }),
      setPhase: (phase) => dispatch({ type: 'SET_PHASE', phase }),
      startNight,
      endNight,
      startDay,
      startVoting,
      endGame,
      restartGame,
    }
  }, [
    state,
    startGame,
    toggleTimer,
    resetTimer,
    advanceNextDay,
    advanceNextPhase,
    startNight,
    endNight,
    startDay,
    startVoting,
    endGame,
    restartGame,
  ])

  return <GameContext.Provider value={value}>{children}</GameContext.Provider>
}

export function useGame() {
  const ctx = useContext(GameContext)
  if (!ctx) throw new Error('useGame musi być używany wewnątrz <GameProvider>')
  return ctx
}
