

export const DEMO_MODE =
  import.meta.env.DEV && !new URLSearchParams(window.location.search).has('live')

const DEMO_NICKS = ['Nika', 'Wilk', 'Szczur', 'Doktor Kot', 'Marek', 'Ola']
const JOIN_INTERVAL_MS = 1200
const CARD_REVEAL_EVERY_S = 20
const NIGHT_READY_EVERY_S = 4

const DEMO_CARDS = {
  Profession: ['Lekarz polowy', 'Inżynier', 'Kucharz', 'Elektryk', 'Nauczycielka', 'Pilot'],
  Health: ['Zdrowy', 'Astma', 'Cukrzyca', 'Świetna kondycja', 'Złamana ręka', 'Alergia'],
  Phobia: ['Klaustrofobia', 'Ciemność', 'Pająki', 'Tłum', 'Brak', 'Wysokość'],
  Hobby: ['Szachy', 'Ogrodnictwo', 'Survival', 'Gitara', 'Wspinaczka', 'Majsterkowanie'],
  Equipment: ['Apteczka', 'Radio', 'Latarka', 'Nóż', 'Filtr wody', 'Zapałki'],
  AgeAndGender: ['34 / K', '51 / M', '27 / K', '45 / M', '19 / K', '62 / M'],
}

let room = null
let nextId = 1
const connections = new Set()
let pendingTimeouts = []
let ticker = null

const uid = (prefix) => `${prefix}-${nextId++}`
const pick = (list) => list[Math.floor(Math.random() * list.length)]
const delay = (value) => new Promise((resolve) => setTimeout(() => resolve(value), 120))

function emit(eventName, payload) {
  connections.forEach((conn) => conn.handlers.get(eventName)?.forEach((fn) => fn(payload)))
}

function clearPending() {
  pendingTimeouts.forEach(clearTimeout)
  pendingTimeouts = []
}

function schedule(fn, ms) {
  pendingTimeouts.push(setTimeout(fn, ms))
}

function phaseSeconds(phase) {
  const s = room.settings
  if (phase === 'DayDiscussion') return (s.dayMinutes ?? 5) * 60
  if (phase === 'NightActions') return s.nightSeconds ?? 60
  if (phase === 'FinalVoting') return s.voteSeconds ?? 45
  return 0
}

function timerDto() {
  const { phase, day, maxDays, timer } = room
  return {
    currentPhase: phase,
    currentDay: day,
    maxDays,
    totalSeconds: timer.total,
    remainingSeconds: timer.remaining,
    isRunning: timer.running,
    isPaused: timer.paused,
    dayProgressPercent: Math.round(((day - 1) / maxDays) * 100),
    days: Array.from({ length: maxDays }, (_, i) => ({
      dayNumber: i + 1,
      status: i + 1 < day || phase === 'Ended' ? 'completed' : i + 1 === day ? 'current' : 'upcoming',
    })),
  }
}

function setPhase(phase, { running = true } = {}) {
  const total = phaseSeconds(phase)
  room.phase = phase
  room.timer = { total, remaining: total, running: running && total > 0, paused: false }
}

function addEvent(eventType, message) {
  const dto = { id: uid('ev'), eventType, message, day: room.day, createdAt: new Date().toISOString() }
  room.events.unshift(dto)
  emit('GameEventCreated', dto)
}

function silencedDtos() {
  return room.silenced.map((playerId) => ({ playerId }))
}

function transition(previousPhase, previousDay, extra = {}) {
  return {
    previousPhase,
    currentPhase: room.phase,
    previousDay,
    currentDay: room.day,
    maxDays: room.maxDays,
    timer: timerDto(),
    silencedPlayers: silencedDtos(),
    ...extra,
  }
}

// ── logika faz (uproszczona kopia GamePhaseService) ──

function goNight() {
  const prev = room.phase
  room.silenced = []
  room.nightReady = 0
  setPhase('NightActions')
  addEvent('PhaseChanged', `Noc ${room.day}: tajne akcje na telefonach.`)
  return transition(prev, room.day)
}

function resolveNight() {
  const prevDay = room.day
  const active = room.players
  const roll = Math.random()
  const victim = pick(active)
  const outcome = roll < 0.5 ? 'PlayerSilenced' : roll < 0.75 ? 'SavedByDoctor' : 'NoSabotage'

  room.silenced = outcome === 'PlayerSilenced' ? [victim.id] : []
  if (prevDay < room.maxDays) {
    room.day = prevDay + 1
    setPhase('DayDiscussion', { running: false })
  } else {
    setPhase('FinalVoting', { running: false })
  }
  addEvent(
    outcome === 'PlayerSilenced' ? 'PlayerSilenced' : 'NightAction',
    outcome === 'PlayerSilenced'
      ? `Sabotaż: ${victim.nickname} traci głos.`
      : outcome === 'SavedByDoctor'
        ? 'Lekarz udaremnił sabotaż.'
        : 'Spokojna noc.'
  )
  return transition('NightActions', prevDay, {
    nightResolution: {
      outcome,
      nightDay: prevDay,
      effectiveOnDay: room.day,
      silencedPlayerId: outcome === 'PlayerSilenced' ? victim.id : null,
      silencedPlayerNickname: outcome === 'PlayerSilenced' ? victim.nickname : null,
      wasBlockedByDoctor: outcome === 'SavedByDoctor',
      summaryMessage: '',
    },
  })
}

function goVoting() {
  const prev = room.phase
  room.silenced = []
  setPhase('FinalVoting')
  addEvent('Voting', 'Rada końcowa: głosowanie finałowe.')
  return transition(prev, room.day)
}

function goEnded() {
  const prev = room.phase
  setPhase('Ended', { running: false })
  const gameResult = Math.random() < 0.5 ? 'SurvivorsWin' : 'TraitorsWin'
  addEvent(
    'System',
    gameResult === 'SurvivorsWin'
      ? 'Śluza zamknięta. Ocaleni przetrwali – zdrajca został za drzwiami.'
      : 'Śluza zamknięta. Zdrajca jest w środku – bunkier upadnie.'
  )
  return transition(prev, room.day, { gameResult })
}

function nextPhase() {
  if (room.phase === 'DayDiscussion') return room.day < room.maxDays ? goNight() : goVoting()
  if (room.phase === 'NightActions') return resolveNight()
  if (room.phase === 'FinalVoting') return goEnded()
  return transition(room.phase, room.day)
}

function revealRandomCard() {
  const hidden = room.players.flatMap((p) =>
    Object.keys(DEMO_CARDS)
      .filter((category) => !p.revealed.includes(category))
      .map((category) => ({ p, category }))
  )
  if (hidden.length === 0) return
  const { p, category } = pick(hidden)
  p.revealed.push(category)
  const value = pick(DEMO_CARDS[category])
  emit('CardRevealed', { playerId: p.id, card: { category, value, description: null, revealedOnDay: room.day } })
  addEvent('CardRevealed', `${p.nickname} odkrywa kartę: ${value}.`)
}

// Serwerowy zegar: tyka co sekundę, po zerze sam przełącza fazę (jak DiscussionTimerHostedService).
function tick() {
  if (!room?.timer.running) return
  room.timer.remaining = Math.max(0, room.timer.remaining - 1)
  const elapsed = room.timer.total - room.timer.remaining

  if (room.phase === 'DayDiscussion' && elapsed > 0 && elapsed % CARD_REVEAL_EVERY_S === 0) revealRandomCard()
  if (room.phase === 'NightActions' && elapsed % NIGHT_READY_EVERY_S === 0 && room.nightReady < room.players.length) {
    room.nightReady += 1
    emit('NightProgressUpdated', {
      nightDay: room.day,
      readyPhonesCount: room.nightReady,
      totalPlayersCount: room.players.length,
    })
  }

  if (room.timer.remaining > 0) {
    emit('TimerUpdated', timerDto())
    return
  }
  room.timer.running = false
  emit('TimerUpdated', timerDto())
  emit('PhaseChanged', nextPhase())
}

// ── REST: te same nazwy i odpowiedzi co api/hostGame.js ──

export const demoApi = {
  async createHostRoom(frontendUrl = window.location.origin) {
    clearPending()
    const code = Array.from({ length: 4 }, () => pick('ABCDEFGHJKLMNPQRSTUVWXYZ23456789')).join('')
    room = {
      id: uid('room'),
      code,
      players: [],
      phase: 'Lobby',
      day: 1,
      maxDays: 5,
      settings: {},
      timer: { total: 0, remaining: 0, running: false, paused: false },
      silenced: [],
      nightReady: 0,
      events: [],
    }
    DEMO_NICKS.forEach((nickname, i) =>
      schedule(() => {
        const player = { id: uid('player'), nickname, isOnline: true, isReady: i !== 2, revealed: [] }
        room.players.push(player)
        emit('PlayerJoined', { id: player.id, nickname, isOnline: true, isReady: player.isReady })
      }, JOIN_INTERVAL_MS * (i + 1))
    )
    return delay({ room: { id: room.id, code, players: [], bunkerCapacity: 5 }, qrCodeBase64: null, joinUrl: `${frontendUrl}/?code=${code}` })
  },

  async updateRoomSettings(_code, settings) {
    room.settings = { ...settings }
    room.maxDays = settings?.days ?? 5
    return delay({ players: room.players, bunkerCapacity: 5 })
  },

  assignRoomCards: () => delay({ ok: true }),

  async assignRoomRoles() {
    clearPending()
    room.day = 1
    setPhase('DayDiscussion')
    addEvent('GameStarted', 'Start gry. Śluza bunkra otwarta.')
    return delay({ timer: timerDto() })
  },

  getRoomPublicCards: () => delay([]),
  getRoomEvents: () => delay(room ? [...room.events] : []),
  getRoomTimer: () => delay(timerDto()),

  async pauseRoomTimer() {
    if (room) Object.assign(room.timer, { running: false, paused: room.timer.remaining > 0 })
    return delay(room ? timerDto() : null)
  },
  async resumeRoomTimer() {
    Object.assign(room.timer, { running: room.timer.remaining > 0, paused: false })
    return delay(timerDto())
  },
  async resetRoomTimer() {
    Object.assign(room.timer, { remaining: room.timer.total, running: true, paused: false })
    return delay(timerDto())
  },
  async startRoomTimer() {
    Object.assign(room.timer, { running: room.timer.remaining > 0, paused: false })
    return delay(timerDto())
  },
  async advanceRoomNextDay() {
    room.day = Math.min(room.maxDays, room.day + 1)
    room.silenced = []
    setPhase('DayDiscussion')
    return delay(timerDto())
  },

  advanceRoomNextPhase: () => delay(nextPhase()),
  startNightPhase: () => delay(goNight()),
  resolveNightPhase: () => delay(resolveNight()),
  startVotingPhase: () => delay(goVoting()),
  endGamePhase: () => delay(goEnded()),

  async acknowledgeMorningReport() {
    Object.assign(room.timer, { remaining: room.timer.total, running: room.timer.total > 0, paused: false })
    return delay({ currentPhase: room.phase, timer: timerDto() })
  },
}

// ── SignalR: obiekt z tym samym interfejsem co HubConnection ──

export function createDemoConnection() {
  const conn = { handlers: new Map() }
  return {
    on(eventName, fn) {
      if (!conn.handlers.has(eventName)) conn.handlers.set(eventName, [])
      conn.handlers.get(eventName).push(fn)
    },
    onreconnecting() {},
    onreconnected() {},
    onclose() {},
    async start() {
      connections.add(conn)
      if (!ticker) ticker = setInterval(tick, 1000)
    },
    invoke: () => Promise.resolve(null),
    async stop() {
      connections.delete(conn)
      if (connections.size === 0) {
        clearInterval(ticker)
        ticker = null
        clearPending()
      }
    },
  }
}
