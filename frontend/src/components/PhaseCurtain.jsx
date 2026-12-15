import { useEffect, useState } from 'react'
import { useGame } from '../context/GameContext.jsx'
import { GAME_RESULT, SABOTAGE } from '../context/gameData.js'
import './PhaseCurtain.css'



const VISIBLE_MS = 1900

function phaseKey({ phase, day }) {
  return phase === 'day' || phase === 'night' ? `${phase}:${day}` : phase
}

function curtainCopy({ phase, day, report, gameResult }, fromPhase) {
  switch (phase) {
    case 'lobby':
      return { tone: 'neutral', kicker: 'Restart protokołu', title: 'Nowa gra', sub: 'Zbiórka ocalałych • zeskanuj nowy kod QR' }
    case 'day':
      return {
        tone: 'day',
        kicker: fromPhase === 'lobby' ? 'Start gry • śluza otwarta' : 'Nowy dzień w bunkrze',
        title: `Dzień ${day}`,
        sub: 'Dyskusja • odkrywanie kart cech',
      }
    case 'night':
      return { tone: 'night', kicker: 'Syrena • zapada noc', title: `Noc ${day}`, sub: 'Wszyscy biorą telefony • tajne akcje' }
    case 'morning': {
      const hit = report?.sabotage === SABOTAGE.HIT
      return {
        tone: hit ? 'alert' : 'day',
        kicker: `Noc ${report?.night ?? day} dobiegła końca`,
        title: 'Świt',
        sub: hit ? 'Ktoś stracił głos • raport poranny' : 'Raport poranny',
      }
    }
    case 'vote':
      return { tone: 'alert', kicker: 'Ostatnia decyzja', title: 'Rada końcowa', sub: 'Głosowanie finałowe na telefonach' }
    case 'ended':
      if (gameResult === GAME_RESULT.WIN) {
        return { tone: 'day', kicker: 'Koniec protokołu', title: 'Ocaleni przetrwali', sub: 'Śluza zamknięta • zdrajca został na zewnątrz' }
      }
      if (gameResult === GAME_RESULT.LOSE) {
        return { tone: 'alert', kicker: 'Koniec protokołu', title: 'Bunkier upadł', sub: 'Śluza zamknięta • zdrajca jest w środku' }
      }
      return { tone: 'neutral', kicker: 'Koniec protokołu', title: 'Śluza zamknięta', sub: 'Bunkier został zamknięty' }
    default:
      return null
  }
}

export default function PhaseCurtain() {
  const game = useGame()
  const key = phaseKey(game)
  const [curtain, setCurtain] = useState({ key, phase: game.phase, visible: false, copy: null })

  // Wzorzec „poprzednia wartość w stanie”: przejście wykrywamy w trakcie renderu.
  if (curtain.key !== key) {
    const copy = curtainCopy(game, curtain.phase)
    setCurtain({ key, phase: game.phase, visible: Boolean(copy), copy })
  }

  useEffect(() => {
    if (!curtain.visible) return undefined
    const id = setTimeout(() => setCurtain((c) => ({ ...c, visible: false })), VISIBLE_MS)
    return () => clearTimeout(id)
  }, [curtain.visible, curtain.key])

  if (!curtain.visible || !curtain.copy) return null
  const { tone, kicker, title, sub } = curtain.copy

  return (
    <div key={curtain.key} className={`pc pc--${tone}`} role="status" aria-live="polite">
      <div className="pc__band">
        <p className="pc__kicker">{kicker}</p>
        <p className="pc__title">{title}</p>
        <p className="pc__sub">{sub}</p>
      </div>
    </div>
  )
}
