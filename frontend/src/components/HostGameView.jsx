import { useCallback, useState } from 'react'
import logo from '../assets/bunker-logo.png'
import { useGame } from '../context/GameContext.jsx'
import { useSound } from '../audio/SoundContext.jsx'
import { formatTime } from '../context/gameData.js'
import MainBoard from './MainBoard.jsx'
import AllPlayers from './AllPlayers.jsx'
import NightScreen from './NightScreen.jsx'
import MorningReport from './MorningReport.jsx'
import RestartDialog from './RestartDialog.jsx'
import './HostLobby.css'
import './HostGameView.css'

const DEFAULT_NAV = [
  { id: 'broadcast', label: 'TRANSMISJA LOKALNA', href: '#', live: true },
  { id: 'host', label: 'PANEL HOSTA', href: '#', current: true },
]

const CONNECTION = {
  stable: { label: 'POŁĄCZENIE STABILNE', tone: 'ok' },
  connecting: { label: 'ŁĄCZENIE…', tone: 'wait' },
  lost: { label: 'BRAK POŁĄCZENIA', tone: 'bad' },
}

const ENDED_COPY = {
  win: 'Ocaleni przetrwali — zdrajca został po drugiej stronie śluzy.',
  lose: 'Bunkier upadł — zdrajca jest w środku, a śluza już się nie otworzy.',
}

const PHASE_COPY = {
  day: { eyebrow: 'Faza dnia: dyskusja', label: 'Dyskusja' },
  night: { eyebrow: 'Faza nocy', title: 'Tajne akcje na telefonach', label: 'Noc' },
  morning: { eyebrow: 'Świt', title: 'Raport poranny', label: 'Raport poranny' },
  vote: { eyebrow: 'Rada końcowa', title: 'Głosowanie: kto wchodzi do bunkra', label: 'Głosowanie' },
  ended: { eyebrow: 'Koniec protokołu', title: 'Bunkier został zamknięty', label: 'Koniec gry' },
}

function TimerCard() {
  const { phase, timer } = useGame()
  const { remaining, total } = timer
  const state =
    remaining === 0
      ? 'is-expired'
      : remaining <= 10
        ? 'is-danger'
        : remaining <= 30
          ? 'is-warning'
          : ''
  const pct = total > 0 ? Math.min(100, Math.max(0, (remaining / total) * 100)) : 0
  const label =
    remaining === 0
      ? 'Czas minął'
      : phase === 'vote'
        ? 'Czas głosowania'
        : phase === 'night'
          ? 'Czas nocy'
          : 'Czas dyskusji'

  return (
    <div className={`hg-timer ${state}`} role="timer" aria-label={label}>
      <div className="hg-timer__row">
        <span>{label}</span>
        <span>{formatTime(total)}</span>
      </div>
      <div className="hg-timer__time">{formatTime(remaining)}</div>
      <div className="hg-timer__bar">
        <div className="hg-timer__fill" style={{ width: `${pct}%` }} />
      </div>
    </div>
  )
}

// Task 20: Pasek postępu dni zasilany stanem z serwera
function DayTabs() {
  const { phase, day, totalDays, daysProgress } = useGame()
  const isFinal = phase === 'vote' || phase === 'ended'

  const dayItems =
    Array.isArray(daysProgress) && daysProgress.length === totalDays
      ? daysProgress.map((d) => ({
          label: `Dzień ${d.dayNumber}`,
          isDone: isFinal || d.status === 'completed',
          isCurrent: !isFinal && d.status === 'current',
        }))
      : Array.from({ length: totalDays }, (_, i) => ({
          label: `Dzień ${i + 1}`,
          isDone: isFinal || i + 1 < day,
          isCurrent: !isFinal && i + 1 === day,
        }))

  const tabs = [
    ...dayItems,
    {
      label: 'Finał',
      isDone: phase === 'ended',
      isCurrent: phase === 'vote',
    },
  ]

  return (
    <nav className="hg-days" style={{ '--tabs': tabs.length }} aria-label="Pasek postępu dni">
      {tabs.map((tab) => (
        <span
          key={tab.label}
          className={`hg-day${tab.isDone ? ' is-done' : ''}${tab.isCurrent ? ' is-current' : ''}`}
          aria-current={tab.isCurrent ? 'step' : undefined}
        >
          {tab.label}
        </span>
      ))}
    </nav>
  )
}

export default function HostGameView({ navItems = DEFAULT_NAV, headerExtra, connection = 'stable' }) {
  const {
    phase,
    day,
    totalDays,
    room,
    topic,
    timer,
    settings,
    night,
    report,
    startNight,
    startVoting,
    advanceNextDay,
    endNight,
    startDay,
    endGame,
    restartGame,
    gameResult,
  } = useGame()
  const { stopAll } = useSound()
  const [restartOpen, setRestartOpen] = useState(false)
  const [restarting, setRestarting] = useState(false)

  // Task 39: dźwięki bieżącej sesji milkną od razu; dźwięk restartu zagra useHostSfx po wejściu do lobby.
  const handleRestart = useCallback(async () => {
    setRestarting(true)
    stopAll()
    await restartGame()
  }, [stopAll, restartGame])
  const closeRestart = useCallback(() => setRestartOpen(false), [])

  const copy = PHASE_COPY[phase] ?? PHASE_COPY.day
  const conn = CONNECTION[connection] ?? CONNECTION.lost
  const isDay = phase === 'day'
  const isNight = phase === 'night'
  const isMorning = phase === 'morning'
  const showTimer = phase === 'day' || phase === 'night' || phase === 'vote'
  const lastDay = day >= totalDays
  const debateState = timer.remaining === 0 ? 'zakończona' : timer.running ? 'trwa' : 'wstrzymana'
  const nightNo = night?.number ?? report?.night ?? day
  const morningNextDay = report?.nextDay ?? day
  const morningIsFinal = report?.nextPhase === 'vote' || report?.nextPhase === 'FinalVoting'
  const dayLength = formatTime((settings.dayMinutes ?? 5) * 60)

  const eyebrow = isDay
    ? `Dzień ${day} — ${copy.eyebrow}`
    : isNight
      ? `Noc ${nightNo} — ${copy.eyebrow}`
      : isMorning
        ? `${copy.eyebrow} — noc ${nightNo} dobiegła końca`
        : copy.eyebrow

  const footerTag = isNight
    ? `NOC ${nightNo} / TAJNE AKCJE`
    : isMorning
      ? `NOC ${nightNo} / RAPORT PORANNY`
      : `DZIEŃ ${day} / ${copy.label.toUpperCase()}`

  return (
    <div className={`host host-game host-game--${phase}`}>
      <header className="host-header">
        <div className="host-brand">
          <img className="host-brand__logo" src={logo} alt="" />
          <div className="host-brand__text">
            <span className="host-brand__name">BUNKIER</span>
            <span className="host-brand__tagline">UKRYTE ZAGROŻENIE</span>
          </div>
        </div>

        <nav className="host-nav" aria-label="Nawigacja hosta">
          {navItems.map((item) => (
            <a
              key={item.id}
              className="host-nav__item"
              href={item.href ?? '#'}
              aria-current={item.current ? 'page' : undefined}
            >
              {item.live && <span className="dot dot--ok" aria-hidden="true" />}
              {item.label}
            </a>
          ))}
        </nav>

        <div className="host-header__right">
          <button
            type="button"
            className="theme-toggle-btn hg-restart-btn"
            onClick={() => setRestartOpen(true)}
            title="Przerwij grę i wróć do lobby"
          >
            <span aria-hidden="true">↻</span> Restart gry
          </button>
          {headerExtra}
          <div className="host-roomtag">
            <span className="host-roomtag__label">KOD POKOJU</span>
            <span className="host-roomtag__code">{room.code}</span>
          </div>
        </div>
      </header>

      <section key={`hero-${phase}`} className="hg-hero hg-enter">
        <div>
          <p className="hg-hero__eyebrow">{eyebrow}</p>
          <h1 className="hg-hero__title">{isDay ? topic : copy.title}</h1>
        </div>
        {showTimer && <TimerCard />}
      </section>

      <DayTabs />

      <main key={`body-${phase}`} className="hg-body hg-enter">
        {isDay ? (
          <>
            <MainBoard />
            <AllPlayers />
          </>
        ) : isNight ? (
          <NightScreen />
        ) : isMorning ? (
          <MorningReport />
        ) : (
          <div className="hg-placeholder">
            <p>
              {phase === 'ended'
                ? ENDED_COPY[gameResult] ?? 'Protokół B-07 został zakończony — brama bunkra jest zamknięta.'
                : `Ekran fazy „${copy.label}” — tajne akcje i głosowanie na smartfonach.`}
            </p>
            <div className="hg-placeholder__actions">
              {phase === 'vote' && (
                <button type="button" className="hg-cta" onClick={endGame}>
                  Zakończ głosowanie i zamknij bunkier →
                </button>
              )}
              {phase === 'ended' && (
                <button type="button" className="hg-cta" onClick={handleRestart} disabled={restarting}>
                  {restarting ? 'Restartowanie…' : 'Nowa gra / Lobby'} <span aria-hidden="true">↻</span>
                </button>
              )}
            </div>
          </div>
        )}
      </main>

      {isDay && (
        <div className="hg-bottom">
          <div>
            <p className="hg-bottom__title">Dzień {day} z {totalDays} • Debata {debateState}</p>
            <p className="hg-bottom__hint">
              {lastDay
                ? 'Następna faza: rada końcowa • głosowanie na telefonach'
                : `Następna faza: noc • ${formatTime(settings.nightSeconds)} • tajne akcje na telefonach`}
            </p>
          </div>
          <div className="hg-bottom__actions">
            {!lastDay && (
              <button type="button" className="hg-ghost" onClick={advanceNextDay}>
                Następny dzień (Dzień {day + 1}) ›
              </button>
            )}
            <button type="button" className="hg-cta" onClick={lastDay ? startVoting : startNight}>
              {lastDay ? 'Rozpocznij głosowanie' : 'Rozpocznij noc'} <span aria-hidden="true">→</span>
            </button>
          </div>
        </div>
      )}

      {isNight && (
        <div className="hg-bottom">
          <div>
            <p className="hg-bottom__title">
              Noc {nightNo} • {timer.remaining === 0 ? 'czas minął' : 'tajne akcje trwają'}
            </p>
            <p className="hg-bottom__hint">
              Następna faza: raport poranny • noc kończy się po czasie lub gdy wszystkie telefony są gotowe
            </p>
          </div>
          <button type="button" className="hg-ghost hg-ghost--lg" onClick={() => endNight()}>
            Zakończ noc teraz <span aria-hidden="true">→</span>
          </button>
        </div>
      )}

      {isMorning && (
        <div className="hg-bottom">
          <div>
            <p className="hg-bottom__title">Raport poranny • noc {nightNo}</p>
            <p className="hg-bottom__hint">
              {morningIsFinal
                ? 'Następna faza: rada końcowa • głosowanie finałowe'
                : `Następna faza: dzień ${morningNextDay} • dyskusja • ${dayLength}`}
            </p>
          </div>
          <button type="button" className="hg-cta" onClick={startDay}>
            {morningIsFinal
              ? 'Rozpocznij głosowanie finałowe'
              : `Rozpocznij dzień ${morningNextDay}`}{' '}
            <span aria-hidden="true">→</span>
          </button>
        </div>
      )}

      <RestartDialog
        open={restartOpen}
        busy={restarting}
        onConfirm={handleRestart}
        onCancel={closeRestart}
      />

      <footer className="host-footer">
        <span>B-07 / PROTOKÓŁ PRZETRWANIA</span>
        <span className="host-footer__tags">
          {footerTag} • TELEFONY = TAJNE KONTROLERY
        </span>
        <span className={`host-footer__conn host-footer__conn--${conn.tone}`}>
          <span className="dot" aria-hidden="true" />
          {conn.label}
        </span>
      </footer>
    </div>
  )
}
