# Testy E2E (Task 40)

Test `full-game.spec.js` przechodzi całą partię: Host (TV) + 4 telefony →
lobby → dzień 1 (odsłonięcie cechy, notatki) → noc (akcje ról) → raport poranny →
dzień 2 → głosowanie → koniec gry → powrót telefonów do poczekalni.

## Pierwsze uruchomienie

```bash
cd frontend
npm install
npx playwright install chromium
```

## Uruchomienie

1. Baza: `docker compose up -d` (w katalogu głównym repozytorium).
2. Backend: `cd backend/Bunker.Api && dotnet run --launch-profile https`.
3. Testy (frontend Vite uruchomi się sam):

```bash
cd frontend
npm run test:e2e          # w tle, wynik w konsoli
npm run test:e2e:ui       # tryb podglądu krok po kroku
npm run test:e2e:report   # raport HTML ostatniego uruchomienia
```

Inny adres frontendu: `E2E_BASE_URL=http://192.168.0.10:5173 npm run test:e2e`.
