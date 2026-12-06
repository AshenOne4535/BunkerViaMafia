const API_URL = import.meta.env.VITE_API_URL || 'https://localhost:7110'

// Task 24: Zdrajca wybiera ofiarę nocy.
// UWAGA: endpoint backendu (Task 23/25) jeszcze nie istnieje – kontrakt do uzgodnienia z backendem:
// POST /api/rooms/{code}/night/action  { playerId, targetPlayerId }
export async function submitNightAction({ roomCode, playerId, targetPlayerId }) {
  const res = await fetch(`${API_URL}/api/rooms/${encodeURIComponent(roomCode)}/night/action`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ playerId, targetPlayerId }),
  })

  const data = await res.json().catch(() => null)
  if (!res.ok) {
    throw new Error(data?.message || data?.error || 'Nie udało się zapisać wyboru ofiary.')
  }
  return data
}
