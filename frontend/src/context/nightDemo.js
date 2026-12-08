// DEMO fazy nocy (Task 28), dopóki serwer nie rozstrzyga nocy.
// TODO (SignalR, Task 23–27): usuń ten plik. Raport przyjdzie z Bunker.Api przez SYNC,
// a liczba gotowych telefonów (night.ready) z nocnych paneli graczy.
import { SABOTAGE, nightRoster } from './gameData.js'

const pick = (list) => list[Math.floor(Math.random() * list.length)]

// Co ile ms kolejny telefon „zatwierdza” nocną akcję (losowo, żeby wyglądało naturalnie).
export const demoReadyDelay = () => 3000 + Math.random() * 4000

// Udaje rozstrzygnięcie nocy po stronie serwera. Zwraca tylko dane jawne (kontrakt `report`).
export function mockNightReport({ day, players }) {
  const active = players.filter((p) => p.status === 'aktywny')
  const roster = nightRoster(players.length)
  const roll = Math.random()

  let sabotage = SABOTAGE.HIT
  if (active.length === 0 || roll < 0.1) sabotage = SABOTAGE.NONE
  else if (roster.doctor && roll < 0.35) sabotage = SABOTAGE.BLOCKED

  return {
    night: day,
    sabotage,
    victimId: sabotage === SABOTAGE.HIT ? pick(active).id : null,
    scientistUsed: roster.scientist ? Math.random() > 0.15 : null,
  }
}
