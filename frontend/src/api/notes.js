const API_URL = import.meta.env.VITE_API_URL || 'https://localhost:7110'

export const DEFAULT_INVESTIGATION_TAGS = [
  { value: 'None', label: 'Brak tagu', tone: 'neutral' },
  { value: 'Trusted', label: 'Zaufany', tone: 'ok' },
  { value: 'Useful', label: 'Przydatny', tone: 'ok' },
  { value: 'Suspicious', label: 'Podejrzany', tone: 'warn' },
  { value: 'Mafia', label: 'Zdrajca', tone: 'danger' },
  { value: 'VoteOut', label: 'Do wyrzucenia', tone: 'danger' },
]

export function normalizeNoteEntry(entry) {
  if (typeof entry === 'string') {
    return { tag: 'None', noteText: entry }
  }
  if (entry && typeof entry === 'object') {
    return {
      tag: typeof entry.tag === 'string' && entry.tag ? entry.tag : 'None',
      noteText: typeof entry.noteText === 'string' ? entry.noteText : '',
    }
  }
  return { tag: 'None', noteText: '' }
}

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

// Task 22: Pobranie dostępnych szybkich tagów śledztwa z backendu.
export async function getInvestigationTags(roomCode) {
  const res = await fetch(
    `${API_URL}/api/rooms/${encodeURIComponent(roomCode)}/investigation/tags`
  )
  if (!res.ok) {
    return DEFAULT_INVESTIGATION_TAGS
  }
  const data = await res.json()
  if (!Array.isArray(data) || data.length === 0) {
    return DEFAULT_INVESTIGATION_TAGS
  }
  return data.map((t) => ({
    value: String(t.value ?? t.Value ?? 'None'),
    label: String(t.label ?? t.Label ?? ''),
    tone: String(t.tone ?? t.Tone ?? 'neutral'),
  }))
}

// Task 22: Pobranie zapisanych prywatnych notatek i tagów gracza z serwera.
export async function getPlayerInvestigationNotes(roomCode, authorPlayerId) {
  const res = await fetch(
    `${API_URL}/api/rooms/${encodeURIComponent(roomCode)}/investigation/player/${encodeURIComponent(authorPlayerId)}`
  )
  if (!res.ok) {
    throw new Error('Nie udało się pobrać notatek śledztwa.')
  }
  const list = await res.json()
  const map = {}
  if (Array.isArray(list)) {
    for (const item of list) {
      const targetId = String(item.targetPlayerId ?? item.TargetPlayerId ?? '').toLowerCase()
      if (!targetId) continue
      map[targetId] = normalizeNoteEntry({
        tag: item.tag ?? item.Tag ?? 'None',
        noteText: item.noteText ?? item.NoteText ?? '',
      })
    }
  }
  return map
}

// Task 22: Zapis lub aktualizacja tagu i notatki o wybranym graczu na serwerze.
export async function savePlayerInvestigationNote({
  roomCode,
  authorPlayerId,
  targetPlayerId,
  tag,
  noteText,
}) {
  const res = await fetch(
    `${API_URL}/api/rooms/${encodeURIComponent(roomCode)}/investigation/notes`,
    {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({
        authorPlayerId,
        targetPlayerId,
        tag: tag || 'None',
        noteText: noteText ?? '',
      }),
    }
  )

  const payload = await res.json().catch(() => null)
  if (!res.ok) {
    throw new Error(payload?.message || payload?.error || 'Nie udało się zapisać notatki.')
  }

  const saved = payload?.note
  return normalizeNoteEntry({
    tag: saved?.tag ?? saved?.Tag ?? tag ?? 'None',
    noteText: saved?.noteText ?? saved?.NoteText ?? noteText ?? '',
  })
}

// Kopia zapasowa na telefonie gracza (osobno dla pokoju i gracza).
const storageKey = (roomCode, playerId) => `bunker:notes:${roomCode}:${playerId}`

export function loadNotes(roomCode, playerId) {
  try {
    const raw = localStorage.getItem(storageKey(roomCode, playerId))
    const parsed = raw ? JSON.parse(raw) : {}
    if (!parsed || typeof parsed !== 'object') return {}

    const normalized = {}
    for (const [key, value] of Object.entries(parsed)) {
      normalized[String(key).toLowerCase()] = normalizeNoteEntry(value)
    }
    return normalized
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
