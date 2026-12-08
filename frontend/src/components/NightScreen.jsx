import { useGame } from '../context/GameContext.jsx'
import { nightRoster } from '../context/gameData.js'
import CrewGrid from './CrewGrid.jsx'
import './NightScreen.css'

function MoonIcon() {
  return (
    <svg viewBox="0 0 48 48" fill="none" stroke="currentColor" strokeWidth="2" strokeLinejoin="round" aria-hidden="true">
      <path d="M36 30.5A15 15 0 0 1 17.5 12a15 15 0 1 0 18.5 18.5z" />
      <path d="M34 9v5M31.5 11.5h5M40 18v3M38.5 19.5h3" strokeLinecap="round" />
    </svg>
  )
}

// Licznik gotowych telefonów: anonimowe segmenty, bez nicków (nie zdradza, kto działa).
function ReadyMeter({ ready, total }) {
  const allReady = total > 0 && ready >= total
  return (
    <div className={`nt-ready${allReady ? ' is-done' : ''}`}>
      <div className="nt-ready__row">
        <span className="hg-label">Telefony gotowe</span>
        <span className="nt-ready__count" aria-live="polite">
          {ready} / {total}
        </span>
      </div>
      <div className="nt-ready__bar" role="progressbar" aria-valuemin={0} aria-valuemax={total} aria-valuenow={ready} aria-label="Telefony, które zakończyły nocną akcję">
        {Array.from({ length: total }, (_, i) => (
          <i key={i} className={i < ready ? 'on' : ''} />
        ))}
      </div>
      <p className="nt-note">
        {allReady
          ? 'Wszystkie telefony zatwierdziły akcje. Za chwilę świt…'
          : 'Każdy gracz zatwierdza ekran nocy, także Ocalali, więc licznik nie zdradza ról.'}
      </p>
    </div>
  )
}

/**
 * Ekran fazy nocy na TV (Task 28). Pokazuje wyłącznie informacje jawne:
 * czas (w nagłówku HostGameView), postęp „gotowych” telefonów, zasady nocy i załogę.
 */
export default function NightScreen() {
  const { night, players } = useGame()
  const roster = nightRoster(players.length)
  const number = night?.number ?? 1
  const ready = night?.ready ?? 0
  const total = night?.total ?? players.filter((p) => p.status === 'aktywny').length

  const steps = [
    {
      key: 'infected',
      role: roster.infected > 1 ? `Zarażeni ×${roster.infected}` : 'Zarażony',
      text: 'Wspólnie wskazują ofiarę sabotażu. Rano straci ona głos na cały dzień.',
      tone: 'danger',
    },
    roster.doctor && {
      key: 'doctor',
      role: 'Lekarz',
      text: 'Chroni jednego gracza. Jeśli trafi w cel Zarażonych, sabotaż przepada.',
    },
    roster.scientist && {
      key: 'scientist',
      role: 'Naukowiec',
      text: 'Bada jednego gracza. Wynik widzi tylko na swoim telefonie.',
    },
  ].filter(Boolean)

  return (
    <div className="nt">
      <section className="nt-console" aria-label={`Noc ${number}`}>
        <div className="nt-hero">
          <div className="nt-moon"><MoonIcon /></div>
          <div>
            <span className="hg-label">Cisza w bunkrze</span>
            <p className="nt-hero__title">Telefony w dłoń. Nikt nie mówi.</p>
            <p className="nt-note">Ekrany telefonów trzymajcie przy sobie. Nikomu nie pokazuj swojej akcji.</p>
          </div>
        </div>

        <ReadyMeter ready={ready} total={total} />

        <div className="nt-steps">
          <header className="hg-panel-head">
            <h2>Tej nocy</h2>
            <span>Role pozostają tajne</span>
          </header>
          <ol className="nt-steps__list">
            {steps.map((s, i) => (
              <li key={s.key} className={`nt-step${s.tone ? ` nt-step--${s.tone}` : ''}`}>
                <span className="nt-step__no">{String(i + 1).padStart(2, '0')}</span>
                <div>
                  <p className="nt-step__role">{s.role}</p>
                  <p className="nt-step__text">{s.text}</p>
                </div>
              </li>
            ))}
          </ol>
          {!roster.doctor && (
            <p className="nt-note">Lekarz i Naukowiec dołączają do gry od 6 graczy.</p>
          )}
        </div>
      </section>

      <CrewGrid
        mode="night"
        title={`Załoga / Noc ${number}`}
        meta={`${total} telefonów w grze`}
        players={players}
      />
    </div>
  )
}
