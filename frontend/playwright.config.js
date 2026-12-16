// Task 40: Testy E2E pełnej partii (Playwright).
// Wymagania przed uruchomieniem: działający backend (dotnet run --launch-profile https)
// oraz baza PostgreSQL (docker compose up -d). Frontend Vite startuje sam (webServer poniżej).
import { defineConfig, devices } from '@playwright/test'

const BASE_URL = process.env.E2E_BASE_URL || 'http://localhost:5173'

export default defineConfig({
  testDir: './e2e',
  timeout: 180_000,
  expect: { timeout: 15_000 },
  fullyParallel: false,
  workers: 1,
  retries: 0,
  reporter: [['list'], ['html', { open: 'never' }]],
  use: {
    baseURL: BASE_URL,
    // Backend w trybie dev używa certyfikatu deweloperskiego HTTPS (localhost:7110)
    ignoreHTTPSErrors: true,
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
    video: 'retain-on-failure',
  },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
  webServer: process.env.E2E_BASE_URL
    ? undefined
    : {
        command: 'npm run dev -- --port 5173 --strictPort',
        url: BASE_URL,
        reuseExistingServer: true,
        timeout: 120_000,
      },
})
