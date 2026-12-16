import { useEffect, useId, useRef } from 'react'
import './RestartDialog.css'

/**
 * Task 39: potwierdzenie „Restart gry” w stylu panelu hosta (TV).
 * Props:
 *  - open       czy okno jest widoczne
 *  - busy       restart w toku (blokuje przyciski)
 *  - onConfirm  () => void
 *  - onCancel   () => void (również Esc i kliknięcie w tło)
 */
export default function RestartDialog({ open, busy = false, onConfirm, onCancel }) {
  const titleId = useId()
  const descId = useId()
  const cancelRef = useRef(null)

  useEffect(() => {
    if (!open) return undefined
    cancelRef.current?.focus()
    const onKey = (e) => {
      if (e.key === 'Escape' && !busy) onCancel()
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [open, busy, onCancel])

  if (!open) return null

  return (
    <div className="rd-backdrop" onClick={busy ? undefined : onCancel}>
      <div
        className="rd-dialog"
        role="alertdialog"
        aria-modal="true"
        aria-labelledby={titleId}
        aria-describedby={descId}
        onClick={(e) => e.stopPropagation()}
      >
        <p className="rd-dialog__eyebrow">Protokół B-07 • Restart</p>
        <h2 id={titleId} className="rd-dialog__title">
          Zrestartować grę?
        </h2>
        <div id={descId} className="rd-dialog__body">
          <p>Bieżąca rozgrywka zostanie przerwana. Wyczyścimy:</p>
          <ul>
            <li>fazę gry, numer dnia i zegar</li>
            <li>odkryte karty, wyciszenia i raporty nocy</li>
            <li>dziennik wydarzeń</li>
          </ul>
          <p>
            Powstanie nowy pokój: gracze dołączą ponownie przez nowy kod QR. Ustawienia gry
            i przełącznik „Dźwięk” zostaną zachowane.
          </p>
        </div>
        <div className="rd-dialog__actions">
          <button ref={cancelRef} type="button" className="hg-ghost hg-ghost--lg" onClick={onCancel} disabled={busy}>
            Anuluj
          </button>
          <button type="button" className="hg-cta rd-dialog__confirm" onClick={onConfirm} disabled={busy}>
            {busy ? 'Restartowanie…' : 'Tak, nowa gra'} <span aria-hidden="true">↻</span>
          </button>
        </div>
      </div>
    </div>
  )
}
