# Próbki dźwięków ekranu hosta (opcjonalne)

Silnik (`src/audio/sfxEngine.js`) gra plik z tego folderu, jeśli jego nazwa = nazwa efektu.
Brak pliku → efekt jest syntezowany w przeglądarce (Web Audio API), więc folder może być pusty.

Format: `.ogg`, `.mp3` lub `.wav`, np. `nightStart.ogg`.

| Plik | Kiedy gra |
|---|---|
| `uiClick` | klik przycisku / kontrolki na TV |
| `toggleOn` | włączenie przełącznika „Dźwięk” |
| `playerJoined` | gracz dołączył do lobby |
| `gameStart` | START GRY |
| `dayStart` | nowy dzień |
| `nightStart` | początek nocy |
| `morningHit` | raport poranny: ktoś stracił głos |
| `morningSafe` | raport poranny: spokojna noc / Lekarz uratował |
| `cardRevealed` | odkrycie karty cechy |
| `tick` | ostatnie 10–4 s zegara |
| `tickCritical` | ostatnie 3 s zegara |
| `timeUp` | zegar 00:00 |
| `voteStart` | głosowanie finałowe |
| `exile` | gracz wygnany |
| `gameEnd` | koniec gry / bunkier skompletowany |
| `restart` | Restart gry |
