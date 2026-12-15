/* eslint-disable react-refresh/only-export-components */
import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState } from 'react'
import { createSfxEngine } from './sfxEngine.js'

// Task 39: jeden kontekst dźwięku dla ekranu hosta (TV).
// Przełącznik „Dźwięk” jest ustawieniem hosta, nie stanem gry: żyje poza GameContext
// i w localStorage, więc przetrwa zmiany faz, „Restart gry” i odświeżenie strony.

const STORAGE_KEY = 'bunker.host.sound'
const UNLOCK_EVENTS = ['pointerdown', 'keydown', 'touchstart']
const CLICKABLE = 'button, a[href], input, select, [role="button"]'

const SoundContext = createContext(null)

function readStoredEnabled() {
  try {
    return localStorage.getItem(STORAGE_KEY) !== 'off'
  } catch {
    return true
  }
}

export function SoundProvider({ children }) {
  const [enabled, setEnabledState] = useState(readStoredEnabled)
  const [unlocked, setUnlocked] = useState(false)
  const engineRef = useRef(null)
  const enabledRef = useRef(enabled)
  const muteClickUntilRef = useRef(0)

  // Polityka autoodtwarzania: AudioContext można uruchomić dopiero po geście użytkownika.
  useEffect(() => {
    const engine = createSfxEngine()
    engineRef.current = engine
    const unlock = () => {
      if (!engine.unlock()) return
      setUnlocked(true)
      UNLOCK_EVENTS.forEach((type) => window.removeEventListener(type, unlock, true))
    }
    UNLOCK_EVENTS.forEach((type) => window.addEventListener(type, unlock, true))
    return () => {
      UNLOCK_EVENTS.forEach((type) => window.removeEventListener(type, unlock, true))
      engine.dispose()
      engineRef.current = null
      setUnlocked(false)
    }
  }, [])

  useEffect(() => {
    try {
      localStorage.setItem(STORAGE_KEY, enabled ? 'on' : 'off')
    } catch {
      // tryb prywatny / brak dostępu do localStorage: ustawienie działa do końca sesji
    }
  }, [enabled])

  const play = useCallback((name, opts) => {
    if (!enabledRef.current) return false
    return engineRef.current?.play(name, opts) ?? false
  }, [])

  const stopAll = useCallback(() => engineRef.current?.stopAll(), [])

  // Przełącznik „Dźwięk”: wyłączenie natychmiast ucina wszystko, włączenie potwierdza klik tumblera.
  const setEnabled = useCallback((next) => {
    const value = Boolean(next)
    if (value === enabledRef.current) return
    enabledRef.current = value
    muteClickUntilRef.current = performance.now() + 100
    if (value) engineRef.current?.play('toggleOn')
    else engineRef.current?.stopAll()
    setEnabledState(value)
  }, [])
  const toggle = useCallback(() => setEnabled(!enabledRef.current), [setEnabled])

  // Suchy klik przekaźnika na każdym przycisku/kontrolce hosta – bez logiki dźwięku w JSX komponentów.
  useEffect(() => {
    const onClick = (e) => {
      if (performance.now() < muteClickUntilRef.current) return
      const el = e.target instanceof Element ? e.target.closest(CLICKABLE) : null
      if (el && !el.disabled) play('uiClick')
    }
    document.addEventListener('click', onClick)
    return () => document.removeEventListener('click', onClick)
  }, [play])

  const value = useMemo(
    () => ({ enabled, unlocked, setEnabled, toggle, play, stopAll }),
    [enabled, unlocked, setEnabled, toggle, play, stopAll]
  )

  return <SoundContext.Provider value={value}>{children}</SoundContext.Provider>
}

export function useSound() {
  const ctx = useContext(SoundContext)
  if (!ctx) throw new Error('useSound musi być używany wewnątrz <SoundProvider>')
  return ctx
}
