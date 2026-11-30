import { useEffect, useRef, useState } from 'react'
import { getOtherPlayers, loadNotes, saveNotes } from '../api/notes'
import './NotesPanel.css'

const NOTE_MAX = 280

// "Doktor Kot" -> "DK", "Szczur" -> "SZ"
function getInitials(nick) {
  const words = nick.trim().split(/\s+/).filter(Boolean)
  const letters =
    words.length > 1
      ? words.slice(0, 2).map((w) => Array.from(w)[0])
      : Array.from(words[0] ?? '?').slice(0, 2)
  return letters.join('').toUpperCase()
}

// Task 21: panel „Notatki" na telefonie – prywatne notatki o pozostałych graczach.
export default function NotesPanel({ roomCode, playerId }) {
  const [players, setPlayers] = useState([])
  const [notes, setNotes] = useState(() => loadNotes(roomCode, playerId))
  const [status, setStatus] = useState('loading') // loading | ready | error
  const [saved, setSaved] = useState(true)
  const [attempt, setAttempt] = useState(0)
  const firstRender = useRef(true)

  useEffect(() => {
    let cancelled = false
    getOtherPlayers(roomCode, playerId)
      .then((list) => {
        if (cancelled) return
        setPlayers(list)
        setStatus('ready')
      })
      .catch(() => {
        if (!cancelled) setStatus('error')
      })
    return () => {
      cancelled = true
    }
  }, [roomCode, playerId, attempt])

  const handleRetry = () => {
    setStatus('loading')
    setAttempt((n) => n + 1)
  }

  // Autozapis notatek (z lekkim opóźnieniem, żeby nie zapisywać przy każdej literze)
  useEffect(() => {
    if (firstRender.current) {
      firstRender.current = false
      return
    }
    setSaved(false)
    const t = setTimeout(() => setSaved(saveNotes(roomCode, playerId, notes)), 500)
    return () => clearTimeout(t)
  }, [notes, roomCode, playerId])

  const handleChange = (id, text) => {
    setNotes((prev) => ({ ...prev, [id]: text.slice(0, NOTE_MAX) }))
  }

  if (status === 'loading') {
    return (
      <p className="notes__status" role="status">
        ŁADOWANIE GRACZY…
      </p>
    )
  }

  if (status === 'error') {
    return (
      <div className="notes__status-wrap">
        <p className="notes__status notes__status--error" role="alert">
          NIE UDAŁO SIĘ POBRAĆ GRACZY
        </p>
        <button type="button" className="notes__retry" onClick={handleRetry}>
          SPRÓBUJ PONOWNIE
        </button>
      </div>
    )
  }

  return (
    <section className="notes" aria-labelledby="notes-title">
      <div className="notes__head">
        <h2 id="notes-title" className="notes__title">
          NOTATKI
        </h2>
        <span className={`notes__saved${saved ? '' : ' notes__saved--pending'}`} aria-live="polite">
          {saved ? 'ZAPISANO' : 'ZAPISYWANIE…'}
        </span>
      </div>
      <p className="notes__hint">Tylko Ty widzisz te notatki. Zapisują się na tym telefonie.</p>

      {players.length === 0 ? (
        <p className="notes__empty">Brak innych graczy w pokoju.</p>
      ) : (
        <ul className="notes__list">
          {players.map((p) => {
            const text = notes[p.id] ?? ''
            return (
              <li key={p.id} className="notes__item">
                <div className="notes__who">
                  <span className="notes__avatar" aria-hidden="true">
                    {getInitials(p.nickname)}
                  </span>
                  <label className="notes__name" htmlFor={`note-${p.id}`}>
                    {p.nickname}
                  </label>
                  <span className="notes__count">
                    {text.length} / {NOTE_MAX}
                  </span>
                </div>
                <textarea
                  id={`note-${p.id}`}
                  className="notes__input"
                  rows={3}
                  maxLength={NOTE_MAX}
                  placeholder="Co o nim wiesz? Co podejrzewasz?"
                  value={text}
                  onChange={(e) => handleChange(p.id, e.target.value)}
                />
              </li>
            )
          })}
        </ul>
      )}
    </section>
  )
}
