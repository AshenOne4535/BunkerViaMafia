const API_URL = import.meta.env.VITE_API_URL || 'https://localhost:7110'

// Lista graczy w pokoju (bez siebie) – do panelu „Notatki" i do nocnego panelu Zdrajcy.
export async function getOtherPlayers(roomCode, myPlayerId) {
  const res = await fetch(`${API_URL}/api/rooms/${encodeURIComponent(roomCode)}`)
  if (!res.ok) {
    throw new Error('Nie udało się pobrać listy graczy.')
  }
  const room = await res.json()
  const myIdLower = String(myPlayerId ?? '').toLowerCase()
  return (room.players || [])
    .filter((p) => String(p.id ?? '').toLowerCase() !== myIdLower)
    .map((p) => ({ id: p.id, nickname: p.nickname, isSilenced: Boolean(p.isSilenced) }))
}

// Notatki są prywatne: trzymamy je tylko na telefonie gracza (osobno dla pokoju i gracza).
const storageKey = (roomCode, playerId) => `bunker:notes:${roomCode}:${playerId}`

export function loadNotes(roomCode, playerId) {
  try {
    const raw = localStorage.getItem(storageKey(roomCode, playerId))
    const parsed = raw ? JSON.parse(raw) : {}
    return parsed && typeof parsed === 'object' ? parsed : {}
  } catch {
    return {}
  }
}

export function saveNotes(roomCode, playerId, notes) {
  try {
    localStorage.setItem(storageKey(roomCode, playerId), JSON.stringify(notes))
    return true
  } catch {
    return false
  }
}
