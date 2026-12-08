import { useGame } from '../context/GameContext.jsx'
import { SABOTAGE, initials, nightRoster } from '../context/gameData.js'
import CrewGrid from './CrewGrid.jsx'
import './MorningReport.css'

function AlertIcon() {
  return (
    <svg viewBox="0 0 64 64" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinejoin="round" aria-hidden="true">
      <path d="M32 6 60 56H4z" />
      <path d="M32 24v14M32 45v3" strokeLinecap="round" />
    </svg>
  )
}

function ShieldIcon() {
  return (
    <svg viewBox="0 0 64 64" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinejoin="round" aria-hidden="true">
      <path d="M32 5 54 13v17c0 14-9 24-22 29C19 54 10 44 10 30V13z" />
      <path d="m22 32 7 7 13-14" strokeLinecap="round" />
    </svg>
  )
}

// Treść banera zależnie od wyniku sabotażu (kontrakt `report` w gameData.js)
function verdict(report, victim, nextDay, isFinalNext) {
  switch (report.sabotage) {
    case SABOTAGE.HIT:
      return {
        tone: 'hit',
        eyebrow: 'Sabotaż udany',
        title: `${victim?.nick ?? report.victimNickname ?? 'Gracz'} traci głos`,
        lead: isFinalNext
          ? 'Sabotaż dosięgnął celu tuż przed głosowaniem finałowym.'
          : `Przez cały dzień ${nextDay} może tylko mruczeć i pokazywać gestami.`,
      }
    case SABOTAGE.BLOCKED:
      return {
        tone: 'safe',
        eyebrow: 'Sabotaż udaremniony',
        title: 'Nikt nie stracił głosu',
        lead: 'Lekarz ochronił cel ataku Zdrajców. Cała załoga może mówić.',
      }
    default:
      return {
        tone: 'safe',
        eyebrow: 'Spokojna noc',
        title: 'Nikt nie stracił głosu',
        lead: 'Tej nocy sabotaż nie pozbawił głosu żadnego z ocalałych.',
      }
  }
}

// Wiersze raportu. Pokazują tylko wynik, nigdy KTO ma rolę ani kogo chronił/badał.
function reportRows(report, roster, victim) {
  const rows = []
  const hit = report.sabotage === SABOTAGE.HIT
  const hasDoctor = report.doctorPresent ?? roster.doctor
  const hasScientist =
    report.scientistPresent ??
    (report.scientistUsed !== null && report.scientistUsed !== undefined
      ? true
      : roster.scientist)

  rows.push({
    key: 'infected',
    role: roster.infected > 1 ? 'Zdrajcy' : 'Zdrajca',
    text: {
      [SABOTAGE.HIT]: `Sabotaż trafił: ${victim?.nick ?? report.victimNickname ?? 'gracz'} zostaje pozbawiony głosu.`,
      [SABOTAGE.BLOCKED]: 'Wskazano cel sabotażu, ale atak został odparty.',
      [SABOTAGE.NONE]: 'Nie przeprowadzono skutecznego sabotażu przed końcem nocy.',
    }[report.sabotage],
    tag: hit ? 'Trafienie' : 'Bez skutku',
    tone: hit ? 'hit' : 'muted',
  })

  if (hasDoctor) {
    const blocked = report.sabotage === SABOTAGE.BLOCKED
    rows.push({
      key: 'doctor',
      role: 'Lekarz',
      text: blocked
        ? 'Ochrona medyczna trafiła w cel sabotażu. Atak anulowany.'
        : report.doctorActed
          ? hit
            ? 'Pełnił dyżur, lecz ochrona nie trafiła w cel ataku.'
            : 'Pełnił nocny dyżur medyczny. Noc minęła spokojnie.'
          : hit
            ? 'Nie zdołał powstrzymać nocnego sabotażu.'
            : 'Nie musiał interweniować tej nocy.',
      tag: blocked ? 'Uratował' : 'Bez wpływu',
      tone: blocked ? 'safe' : 'muted',
    })
  }

  if (hasScientist) {
    const used = Boolean(report.scientistUsed)
    rows.push({
      key: 'scientist',
      role: 'Naukowiec',
      text: used
        ? 'Zbadał jednego gracza. Wynik widzi wyłącznie na swoim telefonie.'
        : 'Nie przeprowadził badania tej nocy.',
      tag: used ? 'Tajny wynik' : 'Brak badania',
      tone: used ? 'info' : 'muted',
    })
  }

  return rows
}

/**
 * Raport poranny na TV (Task 28): wynik nocy + stan załogi przed kolejnym dniem.
 * Przejście dalej: przycisk „Rozpocznij dzień N” w dolnym pasku HostGameView.
 */
export default function MorningReport() {
  const { report, players, day, counts } = useGame()
  if (!report) return null

  const nextDay = report.nextDay ?? day
  const isFinalNext = report.nextPhase === 'vote' || report.nextPhase === 'FinalVoting'
  const roster = nightRoster(players.length)
  const victim =
    report.sabotage === SABOTAGE.HIT && report.victimId
      ? players.find((p) => String(p.id).toLowerCase() === String(report.victimId).toLowerCase()) ??
        null
      : null
  const v = verdict(report, victim, nextDay, isFinalNext)
  const rows = reportRows(report, roster, victim)

  return (
    <div className="mr">
      <section className={`mr-verdict mr-verdict--${v.tone}`} role="status" aria-live="polite">
        <div className="mr-verdict__icon">
          {victim || report.sabotage === SABOTAGE.HIT ? (
            <div className="mr-victim" aria-hidden="true">
              {initials(victim?.nick ?? report.victimNickname ?? '?')}
            </div>
          ) : (
            <ShieldIcon />
          )}
        </div>
        <div className="mr-verdict__text">
          <span className="mr-verdict__eyebrow">
            {v.tone === 'hit' && <AlertIcon />} {v.eyebrow}
          </span>
          <h2 className="mr-verdict__title">{v.title}</h2>
          <p className="mr-verdict__lead">{v.lead}</p>
        </div>
        <dl className="mr-stats">
          <div><dt>Noc</dt><dd>{String(report.night).padStart(2, '0')}</dd></div>
          <div><dt>W grze</dt><dd>{counts.inGame}</dd></div>
          <div><dt>Bez głosu</dt><dd>{counts.muted}</dd></div>
        </dl>
      </section>

      <section className="mr-log" aria-label="Raport z nocy">
        <header className="hg-panel-head">
          <h2>Raport z nocy {report.night}</h2>
          <span>Role pozostają tajne do finału</span>
        </header>
        <ul className="mr-log__list">
          {rows.map((r) => (
            <li key={r.key} className={`mr-row mr-row--${r.tone}`}>
              <span className="mr-row__role">{r.role}</span>
              <p className="mr-row__text">{r.text}</p>
              <span className="mr-row__tag">{r.tag}</span>
            </li>
          ))}
        </ul>
        <p className="mr-rule">
          Utrata głosu trwa jeden dzień. Wyciszony gracz nadal odkrywa kartę cechy, ale nie może mówić w debacie.
        </p>
      </section>

      <CrewGrid
        mode="morning"
        title={isFinalNext ? 'Stan załogi / Finał' : `Stan załogi / Dzień ${nextDay}`}
        meta={`${counts.inGame} w grze • ${counts.muted} bez głosu`}
        players={players}
        victimId={victim?.id ?? report.victimId ?? null}
      />
    </div>
  )
}
