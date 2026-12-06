import { useEffect, useRef, useState } from 'react'
import {
  DEFAULT_INVESTIGATION_TAGS,
  getInvestigationTags,
  getOtherPlayers,
  getPlayerInvestigationNotes,
  loadNotes,
  normalizeNoteEntry,
  saveNotes,
  savePlayerInvestigationNote,
} from '../api/notes'
import './NotesPanel.css'

const NOTE_MAX = 280
const SAVE_DEBOUNCE_MS = 450

// "Doktor Kot" -> "DK", "Szczur" -> "SZ"
function getInitials(nick) {
  const words = nick.trim().split(/\s+/).filter(Boolean)
  const letters =
    words.length > 1
      ? words.slice(0, 2).map((w) => Array.from(w)[0])
      : Array.from(words[0] ?? '?').slice(0, 2)
  return letters.join('').toUpperCase()
}

// Tasks 21 & 22: panel „Notatki" na telefonie – szybkie tagi śledztwa i prywatne notatki o graczach.
export default function NotesPanel({ roomCode, playerId }) {
  const [players, setPlayers] = useState([])
  const [tagOptions, setTagOptions] = useState(DEFAULT_INVESTIGATION_TAGS)
  const [notes, setNotes] = useState(() => loadNotes(roomCode, playerId))
  const [status, setStatus] = useState('loading') // loading | ready | error
  const [saveState, setSaveState] = useState('saved') // saved | saving | local
  const [attempt, setAttempt] = useState(0)

  const mountedRef = useRef(true)
  const notesRef = useRef(notes)
  const timersRef = useRef({})
  const pendingPayloadsRef = useRef({})

  useEffect(() => {
    mountedRef.current = true
    const timers = timersRef.current
    const pendingPayloads = pendingPayloadsRef.current

    return () => {
      mountedRef.current = false
      for (const [key, timerId] of Object.entries(timers)) {
        clearTimeout(timerId)
        delete timers[key]
      }
      for (const [key, payload] of Object.entries(pendingPayloads)) {
        delete pendingPayloads[key]
        savePlayerInvestigationNote(payload).catch(() => {})
      }
    }
  }, [])

  useEffect(() => {
    let cancelled = false

    Promise.all([
      getOtherPlayers(roomCode, playerId),
      getInvestigationTags(roomCode).catch(() => DEFAULT_INVESTIGATION_TAGS),
      getPlayerInvestigationNotes(roomCode, playerId).catch(() => null),
    ])
      .then(([playerList, fetchedTags, serverNotes]) => {
        if (cancelled) return
        setPlayers(playerList)
        setTagOptions(fetchedTags)

        const localMap = loadNotes(roomCode, playerId)
        const merged = { ...localMap }
        if (serverNotes) {
          for (const [targetKey, entry] of Object.entries(serverNotes)) {
            merged[targetKey] = normalizeNoteEntry(entry)
          }
          saveNotes(roomCode, playerId, merged)
        }
        notesRef.current = merged
        setNotes(merged)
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

  const scheduleSync = (targetPlayerId, nextEntry, immediate = false) => {
    const key = String(targetPlayerId).toLowerCase()
    if (timersRef.current[key]) {
      clearTimeout(timersRef.current[key])
      delete timersRef.current[key]
    }

    const payload = {
      roomCode,
      authorPlayerId: playerId,
      targetPlayerId,
      tag: nextEntry.tag,
      noteText: nextEntry.noteText,
    }

    setSaveState('saving')

    const flush = () => {
      delete timersRef.current[key]
      delete pendingPayloadsRef.current[key]
      savePlayerInvestigationNote(payload)
        .then(() => {
          if (!mountedRef.current) return
          if (Object.keys(timersRef.current).length === 0) {
            setSaveState('saved')
          }
        })
        .catch(() => {
          if (!mountedRef.current) return
          setSaveState('local')
        })
    }

    if (immediate) {
      flush()
    } else {
      pendingPayloadsRef.current[key] = payload
      timersRef.current[key] = setTimeout(flush, SAVE_DEBOUNCE_MS)
    }
  }

  const updatePlayerNote = (targetPlayerId, updater, immediate = false) => {
    const key = String(targetPlayerId).toLowerCase()
    const current = normalizeNoteEntry(notesRef.current[key])
    const updated = normalizeNoteEntry(updater(current))
    const nextMap = { ...notesRef.current, [key]: updated }
    notesRef.current = nextMap
    setNotes(nextMap)
    saveNotes(roomCode, playerId, nextMap)
    scheduleSync(targetPlayerId, updated, immediate)
  }

  const handleTagToggle = (targetPlayerId, selectedTag) => {
    updatePlayerNote(
      targetPlayerId,
      (current) => ({
        ...current,
        tag: current.tag === selectedTag ? 'None' : selectedTag,
      }),
      true
    )
  }

  const handleTextChange = (targetPlayerId, text) => {
    const clamped = text.slice(0, NOTE_MAX)
    updatePlayerNote(
      targetPlayerId,
      (current) => ({
        ...current,
        noteText: clamped,
      }),
      false
    )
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

  const quickTags = tagOptions.filter((t) => t.value !== 'None')
  const saveLabel =
    saveState === 'saving'
      ? 'ZAPISYWANIE…'
      : saveState === 'local'
        ? 'ZAPISANO W TELEFONIE'
        : 'ZAPISANO'

  return (
    <section className="notes" aria-labelledby="notes-title">
      <div className="notes__head">
        <h2 id="notes-title" className="notes__title">
          NOTATKI ŚLEDZTWA
        </h2>
        <span
          className={`notes__saved${saveState === 'saving' ? ' notes__saved--pending' : ''}`}
          aria-live="polite"
        >
          {saveLabel}
        </span>
      </div>
      <p className="notes__hint">
        Tylko Ty widzisz te tagi i notatki. Kliknij tag, aby szybko oznaczyć gracza.
      </p>

      {players.length === 0 ? (
        <p className="notes__empty">Brak innych graczy w pokoju.</p>
      ) : (
        <ul className="notes__list">
          {players.map((p) => {
            const key = String(p.id).toLowerCase()
            const entry = normalizeNoteEntry(notes[key])
            const activeTag = quickTags.find((t) => t.value === entry.tag) ?? null
            const itemToneClass = activeTag ? ` notes__item--${activeTag.tone}` : ''

            return (
              <li key={p.id} className={`notes__item${itemToneClass}`}>
                <div className="notes__who">
                  <span className="notes__avatar" aria-hidden="true">
                    {getInitials(p.nickname)}
                  </span>
                  <label className="notes__name" htmlFor={`note-${p.id}`}>
                    {p.nickname}
                  </label>
                  {activeTag && (
                    <span className={`notes__badge notes__badge--${activeTag.tone}`}>
                      {activeTag.label}
                    </span>
                  )}
                  <span className="notes__count">
                    {entry.noteText.length} / {NOTE_MAX}
                  </span>
                </div>

                <div className="notes__tags" role="group" aria-label={`Tagi dla ${p.nickname}`}>
                  {quickTags.map((tagOpt) => {
                    const isActive = entry.tag === tagOpt.value
                    return (
                      <button
                        key={tagOpt.value}
                        type="button"
                        aria-pressed={isActive}
                        className={`notes__tag notes__tag--${tagOpt.tone}${isActive ? ' notes__tag--active' : ''}`}
                        onClick={() => handleTagToggle(p.id, tagOpt.value)}
                      >
                        {tagOpt.label}
                      </button>
                    )
                  })}
                </div>

                <textarea
                  id={`note-${p.id}`}
                  className="notes__input"
                  rows={3}
                  maxLength={NOTE_MAX}
                  placeholder="Co o nim wiesz? Co podejrzewasz?"
                  value={entry.noteText}
                  onChange={(e) => handleTextChange(p.id, e.target.value)}
                />
              </li>
            )
          })}
        </ul>
      )}
    </section>
  )
}
