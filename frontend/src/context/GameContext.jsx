import { createContext, useContext, useEffect, useMemo, useReducer } from 'react'
import { MOCK_GAME, SABOTAGE, createPlayer, formatTime } from './gameData.js'
import { demoReadyDelay, mockNightReport } from './nightDemo.js'

const GameContext = createContext(null)

const activeIds = (players) => players.filter((p) => p.status === 'aktywny').map((p) => p.id)

const dayTimer = (state) => {
  const total = (state.settings?.dayMinutes ?? 5) * 60
  return { total, remaining: total, running: true }
}

// Task 28: start nocy. Timer liczy czas nocy z ustawień lobby (DŁUGOŚĆ NOCY).
function enterNight(state) {
  const total = state.settings?.nightSeconds ?? 60
  return {
    ...state,
    phase: 'night',
    night: { number: state.day, ready: 0, total: activeIds(state.players).length },
    report: null,
    timer: { total, remaining: total, running: true },
  }
}

// Task 28: noc → raport poranny. Utrata głosu trwa tylko jeden dzień, więc
// flaga `muted` jest ustawiana od nowa: ma ją wyłącznie dzisiejsza ofiara.
function enterMorning(state, report) {
  if (!report) return state
  const hit = report.sabotage === SABOTAGE.HIT ? report.victimId : null
  return {
    ...state,
    phase: 'morning',
    report,
    night: state.night ? { ...state.night, ready: state.night.total } : null,
    players: state.players.map((p) => ({ ...p, muted: p.id === hit })),
    timer: { ...state.timer, running: false },
  }
}

const nickOf = (players, id) => players.find((p) => p.id === id)?.nick ?? 'Gracz'

// Wpisy do „Feed wydarzeń” na początek nowego dnia (najnowsze na górze, jak w mocku).
function morningEvents(report, players, nextDay, time) {
  const stamp = Date.now()
  const nightEntry = {
    [SABOTAGE.HIT]: {
      type: 'Sabotaż',
      text: `${nickOf(players, report.victimId)} został pozbawiony głosu po nocnym sabotażu.`,
    },
    [SABOTAGE.BLOCKED]: { type: 'Ochrona', text: 'Lekarz udaremnił nocny sabotaż. Nikt nie stracił głosu.' },
    [SABOTAGE.NONE]: { type: 'Noc', text: 'Spokojna noc. Zarażeni nie wskazali celu.' },
  }[report.sabotage]

  return [
    { id: `d${nextDay}-${stamp}`, time, type: 'Nowy dzień', text: `Rozpoczął się dzień ${nextDay}. Każdy gracz odkrywa jedną kartę.` },
    ...(nightEntry ? [{ id: `n${report.night}-${stamp}`, time, ...nightEntry }] : []),
  ]
}

function reducer(state, action) {
  switch (action.type) {
   
    case 'SYNC':
      return { ...state, ...action.payload }

   
    case 'START_GAME': {
      const { roomCode, settings, players: lobbyPlayers } = action.payload ?? {}

     
      if (!Array.isArray(lobbyPlayers) || lobbyPlayers.length === 0) {
        return {
          ...state,
          phase: 'day',
          timer: { ...state.timer, remaining: state.timer.total, running: true },
        }
      }

      // DEMO: gracze o nickach z MOCK_GAME (Nika, Wilk, Szczur…) dostają przykładowo
      // jedną odkrytą kartę, żeby widać było różnicę otwarte/zakryte.
      // TODO (SignalR): usuń to mapowanie, odkryte karty przyjdą z serwera.
      const demoByNick = new Map(MOCK_GAME.players.map((p) => [p.nick, p]))
      const players = lobbyPlayers.map((lp) => ({
        ...(demoByNick.get(lp.nick) ?? createPlayer(lp)),
        id: lp.id,
        status: 'aktywny',
        muted: false,
      }))
      const total = (settings?.dayMinutes ?? 5) * 60

      return {
        ...state,
        phase: 'day',
        room: { code: roomCode ?? state.room.code },
        day: 1,
        totalDays: settings?.days ?? state.totalDays,
        settings: { ...state.settings, ...settings },
        players,
        debate: { speakerId: players[0].id, spoken: [] },
        timer: { total, remaining: total, running: true },
        events: [
          {
            id: 'e1',
            time: formatTime(total),
            type: 'Nowy dzień',
            text: 'Rozpoczął się dzień 1. Każdy gracz odkrywa jedną kartę.',
          },
        ],
      }
    }

    case 'TICK': {
      if (!state.timer.running) return state
      const remaining = Math.max(0, state.timer.remaining - 1)
      return { ...state, timer: { ...state.timer, remaining, running: remaining > 0 } }
    }

    case 'TOGGLE_TIMER':
      if (state.timer.remaining === 0) return state
      return { ...state, timer: { ...state.timer, running: !state.timer.running } }

    case 'RESET_TIMER':
      return { ...state, timer: { ...state.timer, remaining: state.timer.total, running: false } }

    case 'NEXT_SPEAKER': {
      const order = activeIds(state.players)
      if (order.length === 0) return state
      const done = [...new Set([...state.debate.spoken, state.debate.speakerId])]
      const next = order.find((id) => !done.includes(id))
      return {
        ...state,
        debate: next
          ? { speakerId: next, spoken: done }
          : { speakerId: order[0], spoken: [] }, // wszyscy już mówili: nowy krąg
      }
    }

    case 'SET_PHASE':
      if (action.phase === 'night') return enterNight(state)
      return { ...state, phase: action.phase, timer: { ...state.timer, running: false } }

    // Task 28: kolejny telefon zatwierdził nocną akcję (DEMO; z serwera przyjdzie przez SYNC)
    case 'NIGHT_READY': {
      if (state.phase !== 'night' || !state.night) return state
      const ready = Math.min(state.night.total, state.night.ready + 1)
      return { ...state, night: { ...state.night, ready } }
    }

    // Task 28: koniec nocy, payload = report (kontrakt w gameData.js)
    case 'END_NIGHT':
      if (state.phase !== 'night') return state
      return enterMorning(state, action.report)

    // Task 28: raport poranny → następny dzień
    case 'START_DAY': {
      if (state.phase !== 'morning') return state
      const nextDay = state.day + 1
      const timer = dayTimer(state)
      const order = activeIds(state.players)
      const events = state.report
        ? morningEvents(state.report, state.players, nextDay, formatTime(timer.total))
        : []
      return {
        ...state,
        phase: 'day',
        day: nextDay,
        timer,
        night: null,
        debate: { speakerId: order[0] ?? state.debate.speakerId, spoken: [] },
        events: [...events, ...state.events],
      }
    }

    default:
      return state
  }
}

/**
 * initialPhase: 'lobby' (domyślnie) | 'day' | 'night' | 'morning' | 'vote'
 *   → do testów ekranu bez lobby: <GameProvider initialPhase="day">
 * initialState: własne dane zamiast MOCK_GAME
 */
export function GameProvider({ children, initialPhase = 'lobby', initialState = MOCK_GAME }) {
  const [state, dispatch] = useReducer(reducer, initialState, (init) => {
    const base = { ...init, phase: initialPhase }
    // Testy ekranów Task 28 bez przechodzenia całego dnia
    if (initialPhase === 'night') return enterNight(base)
    if (initialPhase === 'morning') return enterMorning(enterNight(base), mockNightReport(base))
    return base
  })

  // Lokalny zegar. TODO (Task 20): zastąpić zegarem z serwera przez SYNC.
  useEffect(() => {
    if (!state.timer.running) return undefined
    const id = setInterval(() => dispatch({ type: 'TICK' }), 1000)
    return () => clearInterval(id)
  }, [state.timer.running])

  // DEMO nocy (Task 28). TODO (SignalR): usuń oba efekty: night.ready i raport przyjdą przez SYNC.
  const { phase, night } = state
  const nightRemaining = phase === 'night' ? state.timer.remaining : null
  useEffect(() => {
    if (phase !== 'night' || !night || night.ready >= night.total) return undefined
    const id = setTimeout(() => dispatch({ type: 'NIGHT_READY' }), demoReadyDelay())
    return () => clearTimeout(id)
  }, [phase, night])

  // Noc kończy się, gdy minie czas albo wszystkie telefony są gotowe (krótka pauza na efekt).
  const nightDone = phase === 'night' && (nightRemaining === 0 || (night && night.ready >= night.total))
  const { day, players } = state // w nocy się nie zmieniają, więc efekt nie restartuje się
  useEffect(() => {
    if (!nightDone) return undefined
    const id = setTimeout(() => {
      dispatch({ type: 'END_NIGHT', report: mockNightReport({ day, players }) })
    }, 1500)
    return () => clearTimeout(id)
  }, [nightDone, day, players])

  const value = useMemo(() => {
    const { players } = state
    return {
      ...state,
      speaker: players.find((p) => p.id === state.debate.speakerId) ?? null,
      counts: {
        inGame: players.filter((p) => p.status === 'aktywny').length,
        muted: players.filter((p) => p.status === 'aktywny' && p.muted).length,
        exiled: players.filter((p) => p.status === 'wygnany').length,
      },
      syncState: (payload) => dispatch({ type: 'SYNC', payload }),
      startGame: (payload) => dispatch({ type: 'START_GAME', payload }),
      toggleTimer: () => dispatch({ type: 'TOGGLE_TIMER' }),
      resetTimer: () => dispatch({ type: 'RESET_TIMER' }),
      nextSpeaker: () => dispatch({ type: 'NEXT_SPEAKER' }),
      setPhase: (phase) => dispatch({ type: 'SET_PHASE', phase }),
      startNight: () => dispatch({ type: 'SET_PHASE', phase: 'night' }),
      startVoting: () => dispatch({ type: 'SET_PHASE', phase: 'vote' }),
      // Task 28. TODO (SignalR): endNight → wywołanie huba; raport wróci przez SYNC.
      endNight: (report = mockNightReport(state)) => dispatch({ type: 'END_NIGHT', report }),
      startDay: () => dispatch({ type: 'START_DAY' }),
    }
  }, [state])

  return <GameContext.Provider value={value}>{children}</GameContext.Provider>
}


// eslint-disable-next-line react-refresh/only-export-components
export function useGame() {
  const ctx = useContext(GameContext)
  if (!ctx) throw new Error('useGame musi być używany wewnątrz <GameProvider>')
  return ctx
}