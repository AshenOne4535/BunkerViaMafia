const API_URL = import.meta.env.VITE_API_URL || 'https://localhost:7110'

// Lista kandydatów na panelu Nocy (Task 26, 27 & 30):
// Lekarz może chronić również samego siebie (includeSelf = true), Zdrajca i Naukowiec wybierają spośród pozostałych.
export async function getRoomNightPlayers(roomCode, myPlayerId, includeSelf = false) {
  const res = await fetch(`${API_URL}/api/rooms/${encodeURIComponent(roomCode)}`)
  if (!res.ok) {
    throw new Error('Nie udało się pobrać listy graczy.')
  }
  const room = await res.json()
  const myIdLower = String(myPlayerId ?? '').toLowerCase()
  return (room.players || [])
    .filter((p) => includeSelf || String(p.id ?? '').toLowerCase() !== myIdLower)
    .map((p) => ({
      id: p.id,
      nickname: p.nickname,
      isSelf: String(p.id ?? '').toLowerCase() === myIdLower,
      isSilenced: Boolean(p.isSilenced),
    }))
}

export async function getNightStatus(roomCode, playerId) {
  const query = playerId ? `?playerId=${encodeURIComponent(playerId)}` : ''
  const res = await fetch(
    `${API_URL}/api/rooms/${encodeURIComponent(roomCode)}/night/status${query}`
  )
  const data = await res.json().catch(() => null)
  if (!res.ok) {
    throw new Error(data?.message || data?.error || 'Nie udało się pobrać statusu nocy.')
  }
  return data
}

// Task 24, 26, 27 & 30: Zapis nocnej akcji roli (Zdrajca / Lekarz / Naukowiec)
export async function submitNightAction({ roomCode, playerId, targetPlayerId, role }) {
  const code = encodeURIComponent(roomCode)
  const endpoint =
    role === 'Doctor'
      ? `${API_URL}/api/rooms/${code}/night/doctor/protect`
      : role === 'Scientist'
        ? `${API_URL}/api/rooms/${code}/night/scientist/investigate`
        : `${API_URL}/api/rooms/${code}/night/action`

  const res = await fetch(endpoint, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ playerId, targetPlayerId }),
  })

  const data = await res.json().catch(() => null)
  if (!res.ok) {
    throw new Error(data?.message || data?.error || 'Nie udało się zapisać akcji nocnej.')
  }
  return data
}

// Task 30: Potwierdzenie gotowości na ekranie nocnym przez Ocalałego
export async function confirmNightReady({ roomCode, playerId }) {
  const res = await fetch(
    `${API_URL}/api/rooms/${encodeURIComponent(roomCode)}/night/ready`,
    {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ playerId }),
    }
  )

  const data = await res.json().catch(() => null)
  if (!res.ok) {
    throw new Error(data?.message || data?.error || 'Nie udało się potwierdzić gotowości.')
  }
  return data
}
