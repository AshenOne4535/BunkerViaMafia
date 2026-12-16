// Task 40: Test E2E pełnej partii „Bunkier: Ukryte Zagrożenie”.
// Host (TV) + 4 telefony: lobby -> dzień 1 -> noc -> raport poranny -> dzień 2 -> głosowanie
// -> koniec gry -> powrót telefonów do poczekalni (-> opcjonalnie nowa partia, gdy jest Task 37).
import { test, expect, devices } from '@playwright/test'

const PLAYER_NICKS = ['Wilk', 'Nika', 'Szczur', 'Kot']
const PHONE = devices['Pixel 7']

async function openPhone(browser, baseURL) {
  const context = await browser.newContext({
    ...PHONE,
    baseURL,
    ignoreHTTPSErrors: true,
  })
  return context.newPage()
}

async function setHostSetting(host, label, value) {
  const input = host.getByRole('spinbutton', { name: label })
  await input.fill(String(value))
  await input.blur()
  await expect(input).toHaveValue(String(value))
}

// Każdy telefon wykonuje akcję nocną swojej roli albo potwierdza ekran nocy (Ocalały).
async function doNightAction(phone) {
  const panel = phone.locator('.night, .nightwait').first()
  await expect(panel).toBeVisible()

  if (await phone.locator('.nightwait').isVisible()) {
    await phone.locator('.nightwait__btn').click()
    await expect(phone.locator('.nightwait__done')).toBeVisible()
    return 'Ocalały'
  }

  const option = phone.locator('.night__option:not(.night__option--blocked)').first()
  await expect(option).toBeVisible()
  await option.click()
  await phone.locator('.night__confirm').click()
  await expect(phone.locator('.night__done')).toBeVisible()
  return (await phone.locator('.night__kicker').textContent())?.trim()
}

test('pełna partia: lobby → dzień → noc → głosowanie → koniec → powrót do poczekalni', async ({
  page: host,
  browser,
  baseURL,
}) => {
  const phones = []

  await test.step('Host tworzy pokój i ustawia krótką partię (2 dni)', async () => {
    await host.goto('/?host')
    const codeTag = host.locator('.host-roomtag__code')
    await expect(codeTag).toHaveText(/^[A-Z0-9]{4}$/)
    await setHostSetting(host, 'LICZBA DNI', 2)
    await setHostSetting(host, 'DŁUGOŚĆ NOCY', 30)
  })

  const roomCode = (await host.locator('.host-roomtag__code').textContent()).trim()

  await test.step(`4 graczy dołącza do pokoju ${roomCode} z telefonów`, async () => {
    for (const nick of PLAYER_NICKS) {
      const phone = await openPhone(browser, baseURL)
      await phone.goto(`/join?code=${roomCode}`)
      await phone.locator('#nick').fill(nick)
      await phone.locator('.join__button').click()
      await expect(phone.locator('.wait__title')).toHaveText('POŁĄCZONO!')
      phones.push(phone)
    }
    for (const nick of PLAYER_NICKS) {
      await expect(host.getByText(nick, { exact: true }).first()).toBeVisible()
    }
  })

  await test.step('Host startuje grę, każdy telefon dostaje rolę i kartę', async () => {
    await host.locator('.start-btn').click()
    for (const phone of phones) {
      await expect(phone.locator('.ycard__role-name')).toBeVisible()
      await expect(phone.locator('.ycard__day')).toContainText('DZIEŃ 1')
    }
    const roles = await Promise.all(phones.map((p) => p.locator('.ycard__role-name').textContent()))
    expect(roles.map((r) => r.trim())).toContain('ZDRAJCA')
  })

  await test.step('Dzień 1: gracz odsłania cechę, Host widzi ją na TV', async () => {
    const phone = phones[0]
    await phone.locator('.ycard__tile--interactive:enabled').first().click()
    await phone.locator('.ycard__reveal-btn').click()
    const known = phone.locator('.ycard__tile--known').first()
    await expect(known).toBeVisible()
    const value = (await known.locator('.ycard__tile-value').textContent()).trim()
    await expect(host.getByText(value).first()).toBeVisible()
  })

  await test.step('Dzień 1: notatki z szybkim tagiem zapisują się', async () => {
    const phone = phones[1]
    await phone.getByRole('tab', { name: 'NOTATKI' }).click()
    await phone.locator('.notes__tag').first().click()
    await phone.locator('textarea').first().fill('Podejrzanie milczy przy pytaniu o zawód.')
    await expect(phone.locator('.notes__saved').first()).toContainText('ZAPISANO')
    await phone.getByRole('tab', { name: 'KARTA' }).click()
  })

  await test.step('Noc 1: każda rola wykonuje swoją akcję na telefonie', async () => {
    await host.getByRole('button', { name: /Rozpocznij noc/ }).click()
    const done = []
    for (const phone of phones) {
      done.push(await doNightAction(phone))
    }
    test.info().annotations.push({ type: 'noc 1', description: done.join(', ') })
  })

  await test.step('Raport poranny i dzień 2', async () => {
    const startDay2 = host.getByRole('button', { name: /Rozpocznij dzień 2/ })
    // Noc kończy się sama, gdy wszystkie telefony są gotowe; w razie czego Host kończy ją ręcznie.
    if (!(await startDay2.isVisible({ timeout: 8_000 }).catch(() => false))) {
      const endNight = host.getByRole('button', { name: /Zakończ noc teraz/ })
      if (await endNight.isVisible()) await endNight.click()
    }
    await expect(startDay2).toBeVisible({ timeout: 45_000 })
    await startDay2.click()
    for (const phone of phones) {
      await expect(phone.locator('.ycard__day')).toContainText('DZIEŃ 2')
    }
  })

  await test.step('Task 36: odświeżenie strony telefonu przywraca sesję z localStorage i SignalR', async () => {
    const phone = phones[0]
    const roleBefore = (await phone.locator('.ycard__role-name').textContent()).trim()
    await phone.reload()
    await expect(phone.locator('.ycard__day')).toContainText('DZIEŃ 2')
    await expect(phone.locator('.ycard__role-name')).toHaveText(roleBefore)
    await expect(phone.locator('.ycard__tile--known')).toHaveCount(1)
  })

  await test.step('Dzień 2 (ostatni): głosowanie finałowe i koniec gry', async () => {
    await host.getByRole('button', { name: /Rozpocznij głosowanie/ }).click()
    for (const phone of phones) {
      await expect(phone.locator('.ycard__phase')).toContainText('GŁOSOWANIE KOŃCOWE')
    }
    // Do czasu ekranu głosowania (Task 34/35) Host zamyka głosowanie ręcznie;
    // gdy przycisku nie ma, partia kończy się po czasie głosowania.
    const endVoting = host.getByRole('button', { name: /Zakończ głosowanie/ })
    if (await endVoting.isVisible({ timeout: 5_000 }).catch(() => false)) {
      await endVoting.click()
    }
    for (const phone of phones) {
      await expect(phone.locator('.ycard__day')).toHaveText(/KONIEC/, { timeout: 150_000 })
      await expect(phone.locator('.gameover')).toBeVisible()
    }
  })

  await test.step('Po finale: telefony wracają do poczekalni tego samego pokoju', async () => {
    for (const phone of phones) {
      await phone.getByRole('button', { name: 'WRÓĆ DO POCZEKALNI' }).click()
      await expect(phone.locator('.wait__title')).toHaveText('KONIEC PARTII')
      await expect(phone.locator('.wait__room-code')).toContainText(roomCode)
      await expect(phone.locator('.wait__row:not(.wait__row--empty)')).toHaveCount(PLAYER_NICKS.length)
    }
  })

  await test.step('Nowa partia w tym samym pokoju (gdy Host ma „Zagraj ponownie”, Task 37)', async () => {
    const playAgain = host.getByRole('button', { name: /Zagraj ponownie/i })
    if (!(await playAgain.isVisible({ timeout: 3_000 }).catch(() => false))) {
      test.info().annotations.push({
        type: 'pominięto',
        description: 'Brak przycisku „Zagraj ponownie” na TV (Task 37 jeszcze nie scalony).',
      })
      return
    }
    await playAgain.click()
    const start = host.locator('.start-btn')
    if (await start.isVisible({ timeout: 10_000 }).catch(() => false)) await start.click()
    for (const phone of phones) {
      await expect(phone.locator('.ycard__role-name')).toBeVisible({ timeout: 30_000 })
      await expect(phone.locator('.ycard__day')).toContainText('DZIEŃ 1')
    }
  })

  for (const phone of phones) await phone.context().close()
})
