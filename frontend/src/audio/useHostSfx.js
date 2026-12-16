import { useEffect, useRef } from 'react'
import { useGame } from '../context/GameContext.jsx'
import { GAME_RESULT, SABOTAGE } from '../context/gameData.js'
import { useSound } from './SoundContext.jsx'

// Task 39: mapowanie stanu gry na efekty dźwiękowe ekranu hosta.
// Hook tylko obserwuje GameContext (stan z serwera przez SignalR), więc dźwięk zawsze
// odpowiada temu, co faktycznie widać na TV, bez względu na to, kto zmienił fazę.

const COUNTDOWN_FROM = 10
const CRITICAL_FROM = 3
const TIMED_PHASES = new Set(['day', 'night', 'vote'])

function phaseCue(from, to, sabotage, gameResult) {
  switch (to) {
    case 'lobby':
      return from ? 'restart' : null
    case 'day':
      return from === 'lobby' ? 'gameStart' : 'dayStart'
    case 'night':
      return 'nightStart'
    case 'morning':
      return sabotage === SABOTAGE.HIT ? 'morningHit' : 'morningSafe'
    case 'vote':
      return 'voteStart'
    case 'ended':
      return gameResult === GAME_RESULT.WIN
        ? 'gameEndWin'
        : gameResult === GAME_RESULT.LOSE
          ? 'gameEndLose'
          : 'gameEnd'
    default:
      return null
  }
}

function countRevealed(players) {
  return players.reduce(
    (sum, p) => sum + Object.values(p.traits ?? {}).filter((t) => t?.revealed).length,
    0
  )
}

export function useHostSfx() {
  const { phase, day, report, timer, lobbyPlayers, players, counts, gameResult } = useGame()
  const { play } = useSound()
  const prev = useRef(null)

  const lobbyCount = lobbyPlayers.length
  const revealed = countRevealed(players)
  const { remaining, running } = timer
  const sabotage = report?.sabotage ?? null
  const exiled = counts.exiled

  useEffect(() => {
    const last = prev.current
    prev.current = { phase, day, sabotage, lobbyCount, revealed, exiled, remaining }
    if (!last) return

    // 1. Zmiana fazy (albo nowego dnia w fazie dnia) ma pierwszeństwo przed resztą.
    if (last.phase !== phase || (phase === 'day' && last.day !== day)) {
      const cue = phaseCue(last.phase === phase ? 'day' : last.phase, phase, sabotage, gameResult)
      if (cue) play(cue)
      return
    }

    // 2. Raport poranny doszedł z serwera już po otwarciu ekranu świtu (MorningReportReady).
    if (phase === 'morning' && sabotage !== last.sabotage) {
      play(sabotage === SABOTAGE.HIT ? 'morningHit' : 'morningSafe')
      return
    }

    // 3. Wygnanie gracza (nie wchodzi do bunkra): rozhermetyzowanie śluzy.
    if (exiled > last.exiled) {
      play('exile')
      return
    }

    // 4. Lobby: nowy gracz dołączył.
    if (phase === 'lobby' && lobbyCount > last.lobbyCount) {
      play('playerJoined')
      return
    }

    // 5. Odkrycie karty cechy na TV.
    if (revealed > last.revealed) {
      play('cardRevealed')
      return
    }

    // 6. Ostatnie 10 s zegara: coraz gęstszy licznik Geigera, ostatnie 3 s – niski impuls alarmu.
    if (!TIMED_PHASES.has(phase) || remaining === last.remaining) return
    if (remaining === 0 && last.remaining > 0) play('timeUp')
    else if (running && remaining > 0 && remaining <= COUNTDOWN_FROM && remaining < last.remaining) {
      if (remaining <= CRITICAL_FROM) play('tickCritical')
      else play('tick', { intensity: COUNTDOWN_FROM + 1 - remaining })
    }
  }, [phase, day, sabotage, gameResult, lobbyCount, revealed, exiled, remaining, running, play])
}
