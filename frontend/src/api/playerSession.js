const API_URL = import.meta.env.VITE_API_URL || 'https://localhost:7110'

const PLAYER_SESSION_KEY = 'bunker:playerSession'
const HOST_ROOM_KEY = 'bunker:hostRoomCode'

// Task 36: Odczyt zapisanej sesji gracza z localStorage z uwzględnieniem kodu pokoju w URL (?code=...)
export function loadStoredPlayerSession() {
  try {
    const params = new URLSearchParams(window.location.search)
    if (params.has('fresh') || params.has('new')) {
      return null
    }

    const raw = localStorage.getItem(PLAYER_SESSION_KEY)
    if (!raw) return null

    const parsed = JSON.parse(raw)
    if (
      !parsed ||
      typeof parsed !== 'object' ||
      typeof parsed.roomCode !== 'string' ||
      typeof parsed.playerId !== 'string' ||
      !parsed.roomCode ||
      !parsed.playerId
    ) {
      return null
    }

    const normalizedSavedCode = parsed.roomCode.trim().toUpperCase()
    const urlCode = (params.get('code') || '').trim().toUpperCase()

    // Jeśli gracz zeskanował kod QR INNEGO pokoju, czyścimy starą sesję
    if (urlCode && urlCode.length === 4 && urlCode !== normalizedSavedCode) {
      localStorage.removeItem(PLAYER_SESSION_KEY)
      return null
    }

    return {
      roomCode: normalizedSavedCode,
      playerId: parsed.playerId,
      nick: typeof parsed.nick === 'string' && parsed.nick ? parsed.nick : 'Gracz',
      wasInGame: Boolean(parsed.wasInGame),
      savedAt: parsed.savedAt ?? null,
    }
  } catch {
    return null
  }
}

export function saveStoredPlayerSession({ roomCode, playerId, nick, wasInGame = false }) {
  if (!roomCode || !playerId) return false
  try {
    localStorage.setItem(
      PLAYER_SESSION_KEY,
      JSON.stringify({
        roomCode: String(roomCode).trim().toUpperCase(),
        playerId: String(playerId),
        nick: String(nick ?? 'Gracz').trim(),
        wasInGame: Boolean(wasInGame),
        savedAt: new Date().toISOString(),
      })
    )
    return true
  } catch {
    return false
  }
}

export function updateStoredPlayerGameFlag(wasInGame) {
  try {
    const raw = localStorage.getItem(PLAYER_SESSION_KEY)
    if (!raw) return
    const parsed = JSON.parse(raw)
    if (!parsed || typeof parsed !== 'object') return
    localStorage.setItem(
      PLAYER_SESSION_KEY,
      JSON.stringify({ ...parsed, wasInGame: Boolean(wasInGame) })
    )
  } catch {
    // ignorujemy błąd dostępu do localStorage
  }
}

export function clearStoredPlayerSession() {
  try {
    localStorage.removeItem(PLAYER_SESSION_KEY)
  } catch {
    // ignorujemy błąd dostępu do localStorage
  }
}

// Task 36: Pamięć kodu pokoju Hosta (TV) w sessionStorage na wypadek przypadkowego odświeżenia karty F5
export function loadStoredHostRoomCode() {
  try {
    const code = sessionStorage.getItem(HOST_ROOM_KEY)
    return code && /^[A-Z0-9]{4}$/i.test(code.trim()) ? code.trim().toUpperCase() : null
  } catch {
    return null
  }
}

export function saveStoredHostRoomCode(roomCode) {
  if (!roomCode) return
  try {
    sessionStorage.setItem(HOST_ROOM_KEY, String(roomCode).trim().toUpperCase())
  } catch {
    // ignorujemy błąd dostępu do sessionStorage
  }
}

export function clearStoredHostRoomCode() {
  try {
    sessionStorage.removeItem(HOST_ROOM_KEY)
  } catch {
    // ignorujemy błąd dostępu do sessionStorage
  }
}

// Task 36: Pobranie pełnego stanu sesji gracza z backendu po odświeżeniu lub Reconnect SignalR
export async function fetchPlayerSession(roomCode, playerId) {
  const code = encodeURIComponent(String(roomCode).trim().toUpperCase())
  const pid = encodeURIComponent(playerId)
  const res = await fetch(`${API_URL}/api/rooms/${code}/sessions/player/${pid}`)

  if (res.status === 404) {
    const err = new Error('Sesja gracza wygasła lub pokój nie istnieje.')
    err.notFound = true
    throw err
  }

  const data = await res.json().catch(() => null)
  if (!res.ok) {
    throw new Error(data?.message || data?.error || 'Nie udało się przywrócić sesji gracza.')
  }
  return data
}

export async function leavePlayerSession(roomCode, playerId) {
  clearStoredPlayerSession()
  if (!roomCode || !playerId) return null

  const code = encodeURIComponent(String(roomCode).trim().toUpperCase())
  const pid = encodeURIComponent(playerId)
  try {
    const res = await fetch(`${API_URL}/api/rooms/${code}/sessions/player/${pid}/leave`, {
      method: 'POST',
    })
    return await res.json().catch(() => null)
  } catch {
    return null
  }
}

const TRAIT_ORDER = ['Profession', 'Health', 'Phobia', 'Hobby', 'Equipment', 'AgeAndGender']

export function mapSessionSnapshotToCard(snapshot) {
  if (!snapshot) return null
  const byCategory = Object.fromEntries(
    (snapshot.cards || []).map((c) => [c.category, c])
  )

  return {
    roomCode: snapshot.roomCode,
    day: snapshot.currentDay ?? 1,
    phase: snapshot.currentPhase ?? 'Lobby',
    timeLeft: snapshot.timer?.formattedTime ?? '--:--',
    role: snapshot.role && snapshot.role !== 'None' ? snapshot.role : null,
    isSilenced: Boolean(snapshot.isSilenced),
    silenceMessage: snapshot.isSilenced ? snapshot.silenceMessage || '' : '',
    traits: TRAIT_ORDER.map((category) => {
      const c = byCategory[category]
      return {
        id: c?.id ?? null,
        category,
        value: c?.value ?? '—',
        isRevealed: Boolean(c?.isRevealed),
        revealedOnDay: c?.revealedOnDay ?? null,
      }
    }),
  }
}
