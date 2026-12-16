import { initials } from '../context/gameData.js'
import './CrewGrid.css'

// Siatka załogi na ekranach Noc / Raport poranny (Task 28).
// Celowo NIE pokazuje kart cech ani ról: w nocy wszystkie kafelki wyglądają tak samo,
// żeby z TV nie dało się wyczytać, kto wykonuje nocną akcję.
function statusOf(player, mode, victimId) {
  if (player.status === 'wygnany') return { tone: 'exiled', label: 'Wygnany' }
  if (player.isOnline === false) return { tone: 'offline', label: 'Rozłączony' }
  if (mode === 'night') return { tone: 'sleep', label: 'Śpi' }
  const isVictim =
    victimId != null
      ? String(player.id).toLowerCase() === String(victimId).toLowerCase()
      : Boolean(player.muted)
  if (isVictim) return { tone: 'hit', label: 'Pozbawiony głosu' }
  return { tone: 'ok', label: 'Aktywny' }
}

/**
 * Props:
 *  - title     nagłówek panelu, np. „Załoga / Noc 2”
 *  - meta      tekst po prawej w nagłówku
 *  - mode      'night' | 'morning'
 *  - victimId  (morning) id gracza, który stracił głos
 */
export default function CrewGrid({ title, meta, players, mode, victimId = null }) {
  return (
    <section className={`cg cg--${mode}`} aria-label={title}>
      <header className="hg-panel-head cg__head">
        <h2>{title}</h2>
        {meta && <span>{meta}</span>}
      </header>
      <ul className="cg__list">
        {players.map((p) => {
          const st = statusOf(p, mode, victimId)
          return (
            <li key={p.id} className={`cg-tile cg-tile--${st.tone}`}>
              <div className="cg-avatar" aria-hidden="true">{initials(p.nick)}</div>
              <span className="cg-tile__nick">{p.nick}</span>
              <span className="cg-tile__status">{st.label}</span>
            </li>
          )
        })}
      </ul>
    </section>
  )
}
