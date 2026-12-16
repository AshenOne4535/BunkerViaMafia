// Task 39: silnik efektów dźwiękowych ekranu hosta (TV) – paleta „bunkier”.
// Hybryda: jeśli w src/assets/sfx/ leży plik o nazwie efektu (np. nightStart.ogg), gra plik;
// w przeciwnym razie efekt jest syntezowany proceduralnie przez Web Audio API
// (bufor szumu + filtry BiquadFilterNode + obwiednie GainNode). Działa bez żadnych plików.
//
// Paleta: mechanika przemysłowa (uderzenia, rygle, hydraulika śluz, przekaźniki),
// łączność analogowa (szum i squelch radia, licznik Geigera, dalekopis),
// atmosfera schronu (buczenie generatorów, stłumione alarmy, „stary głośnik interkomu”).

const MASTER_VOLUME = 0.8
const STOP_FADE_S = 0.03
const DUPLICATE_WINDOW_MS = 350
const JITTER = 0.04 // ±4% wysokości / filtra dla powtarzalnych efektów

// Opcjonalne próbki: src/assets/sfx/<nazwaEfektu>.(mp3|ogg|wav) mają pierwszeństwo przed syntezą.
const SAMPLE_URLS = Object.fromEntries(
  Object.entries(
    import.meta.glob('../assets/sfx/*.{mp3,ogg,wav}', { eager: true, query: '?url', import: 'default' })
  ).map(([path, url]) => [path.split('/').pop().replace(/\.\w+$/, ''), url])
)

const jitter = (value, amount = JITTER) => value * (1 + (Math.random() * 2 - 1) * amount)

// ── Klocki syntezy. Każdy zwraca czas końca (s, względem startu efektu). ──

function envelope(param, t0, { attack = 0.005, hold = 0, release = 0.2, peak = 1 }) {
  param.setValueAtTime(0.0001, t0)
  param.exponentialRampToValueAtTime(peak, t0 + attack)
  param.setValueAtTime(peak, t0 + attack + hold)
  param.exponentialRampToValueAtTime(0.0001, t0 + attack + hold + release)
  return attack + hold + release
}

function osc(s, out, { at = 0, type = 'sine', freq, freqEnd, attack, hold, release, peak }) {
  const t0 = s.t + at
  const o = s.ctx.createOscillator()
  const g = s.ctx.createGain()
  o.type = type
  o.frequency.setValueAtTime(freq, t0)
  const len = envelope(g.gain, t0, { attack, hold, release, peak })
  if (freqEnd) o.frequency.exponentialRampToValueAtTime(freqEnd, t0 + len)
  o.connect(g).connect(out)
  o.start(t0)
  o.stop(t0 + len + 0.02)
  return at + len
}

function noise(s, out, { at = 0, filter = 'bandpass', freq = 1000, freqEnd, q = 1, attack, hold, release, peak }) {
  const t0 = s.t + at
  const src = s.ctx.createBufferSource()
  const f = s.ctx.createBiquadFilter()
  const g = s.ctx.createGain()
  src.buffer = s.noise
  src.loop = true
  f.type = filter
  f.Q.value = q
  f.frequency.setValueAtTime(freq, t0)
  const len = envelope(g.gain, t0, { attack, hold, release, peak })
  if (freqEnd) f.frequency.exponentialRampToValueAtTime(freqEnd, t0 + len)
  src.connect(f).connect(g).connect(out)
  src.start(t0, Math.random() * (s.noise.duration - 0.1))
  src.stop(t0 + len + 0.02)
  return at + len
}

// „Stary głośnik interkomu”: pasmo ~350–2800 Hz i lekkie przesterowanie.
function intercom(s, out) {
  const hp = s.ctx.createBiquadFilter()
  const lp = s.ctx.createBiquadFilter()
  const shaper = s.ctx.createWaveShaper()
  hp.type = 'highpass'
  hp.frequency.value = 350
  lp.type = 'lowpass'
  lp.frequency.value = 2800
  lp.Q.value = 1.4
  shaper.curve = s.drive
  hp.connect(lp).connect(shaper).connect(out)
  return hp
}

// Suchy klik przemysłowego przełącznika / przekaźnika: impuls + mikrorezonans metalu.
function relay(s, out, at = 0, peak = 0.5, p = 1) {
  noise(s, out, { at, filter: 'highpass', freq: 1800 * p, attack: 0.001, release: 0.012, peak })
  osc(s, out, { at, type: 'triangle', freq: 2600 * p, attack: 0.001, release: 0.04, peak: peak * 0.25 })
  return osc(s, out, { at, freq: 190 * p, attack: 0.001, release: 0.03, peak: peak * 0.5 })
}

// Głuchy, sub-basowy cios (zamknięcie drzwi, śluzy).
function thud(s, out, at = 0, peak = 0.9, p = 1) {
  noise(s, out, { at, filter: 'lowpass', freq: 220 * p, q: 0.7, attack: 0.003, release: 0.28, peak: peak * 0.7 })
  return osc(s, out, { at, freq: 92 * p, freqEnd: 34 * p, attack: 0.004, release: 0.7, peak })
}

// Szczęk rygla: nieharmoniczne alikwoty metalu + szum transjentu.
function clank(s, out, at = 0, peak = 0.35, p = 1) {
  const metal = s.ctx.createBiquadFilter()
  metal.type = 'bandpass'
  metal.frequency.value = 1700 * p
  metal.Q.value = 0.9
  metal.connect(out)
  noise(s, out, { at, filter: 'highpass', freq: 3000, attack: 0.001, release: 0.03, peak: peak * 0.8 })
  return [1, 2.76, 5.4, 8.93].reduce(
    (end, ratio, i) =>
      Math.max(end, osc(s, metal, { at, type: 'triangle', freq: 330 * p * ratio, attack: 0.001, release: 0.38 - i * 0.07, peak: peak / (i + 1) })),
    0
  )
}

// Pneumatyczny wydech / upuszczane powietrze.
const hiss = (s, out, at, dur, peak, from, to) =>
  noise(s, out, { at, filter: 'bandpass', freq: from, freqEnd: to, q: 0.6, attack: 0.04, hold: dur * 0.45, release: dur * 0.55, peak })

// Buczenie generatora.
function hum(s, out, { at = 0, dur = 1, peak = 0.25, base = 50, baseEnd, cutoff = 260 }) {
  const lp = s.ctx.createBiquadFilter()
  lp.type = 'lowpass'
  lp.frequency.value = cutoff
  lp.connect(out)
  osc(s, lp, { at, type: 'sawtooth', freq: base, freqEnd: baseEnd, attack: dur * 0.3, hold: dur * 0.3, release: dur * 0.4, peak })
  return osc(s, out, { at, freq: base * 2, freqEnd: baseEnd && baseEnd * 2, attack: dur * 0.3, hold: dur * 0.3, release: dur * 0.4, peak: peak * 0.4 })
}

// Trzaski licznika Geigera: `count` impulsów rozrzuconych w `spread` sekundach.
function geiger(s, out, { at = 0, count = 3, spread = 0.8, peak = 0.45 }) {
  let end = at
  for (let i = 0; i < count; i++) {
    const t = at + Math.random() * spread
    end = Math.max(end, noise(s, out, { at: t, filter: 'highpass', freq: jitter(3800, 0.1), attack: 0.0008, release: 0.004, peak: peak * (0.5 + Math.random() * 0.5) }))
  }
  return end
}

// Stłumiony, dwutonowy alarm z głośnika interkomu.
function alarm(s, out, { at = 0, cycles = 2, peak = 0.22, low = 440, high = 587, step = 0.32 }) {
  const ic = intercom(s, out)
  let end = at
  for (let i = 0; i < cycles * 2; i++) {
    end = osc(s, ic, { at: at + i * step, type: 'square', freq: i % 2 ? high : low, attack: 0.02, hold: step * 0.6, release: step * 0.35, peak })
  }
  return end
}

// Squelch krótkofalówki + dwa tony sygnału łączności.
function radio(s, out, p = 1, tones = [1250, 1650]) {
  const ic = intercom(s, out)
  noise(s, ic, { filter: 'bandpass', freq: 1800 * p, q: 0.5, attack: 0.005, hold: 0.05, release: 0.1, peak: 0.35 })
  return tones.reduce(
    (end, f, i) => Math.max(end, osc(s, ic, { at: 0.17 + i * 0.1, type: 'sine', freq: f * p, attack: 0.005, hold: 0.05, release: 0.02, peak: 0.3 })),
    0
  )
}

// Seria dalekopisu zakończona stemplem.
function teletype(s, out, p = 1) {
  let t = 0
  for (let i = 0; i < 7; i++) {
    noise(s, out, { at: t, filter: 'bandpass', freq: jitter(2200 * p, 0.08), q: 3, attack: 0.001, release: 0.018, peak: 0.4 })
    t += 0.028 + Math.random() * 0.02
  }
  noise(s, out, { at: t + 0.05, filter: 'lowpass', freq: 900 * p, attack: 0.002, release: 0.09, peak: 0.6 })
  return osc(s, out, { at: t + 0.05, freq: 130 * p, freqEnd: 70, attack: 0.002, release: 0.12, peak: 0.45 })
}

// Ciężka śluza hermetyczna: szczęk rygla → sub-bas → drugi rygiel → wydech pneumatyki.
function airlock(s, out, at = 0, weight = 1) {
  clank(s, out, at, 0.3)
  thud(s, out, at + 0.07, 0.9 * weight)
  clank(s, out, at + 0.34, 0.22, 0.8)
  return hiss(s, out, at + 0.42, 0.9 * weight, 0.22, 2400, 700)
}

// Pogłos „echa” (dalekie odbicia): wejście → sucho + pętla opóźnienia z filtrem.
function echo(s, out, { time = 0.34, feedback = 0.35, wet = 0.4, cutoff = 2200 } = {}) {
  const input = s.ctx.createGain()
  const delay = s.ctx.createDelay(2)
  const fb = s.ctx.createGain()
  const lp = s.ctx.createBiquadFilter()
  const wetGain = s.ctx.createGain()
  delay.delayTime.value = time
  fb.gain.value = feedback
  lp.type = 'lowpass'
  lp.frequency.value = cutoff
  wetGain.gain.value = wet
  input.connect(out)
  input.connect(delay)
  delay.connect(lp).connect(fb).connect(delay)
  lp.connect(wetGain).connect(out)
  return input
}

// Wolne vibrato / falowanie parametru (LFO).
function lfo(s, param, { at = 0, dur = 1, rate = 5, depth = 6 }) {
  const o = s.ctx.createOscillator()
  const g = s.ctx.createGain()
  o.frequency.value = rate
  g.gain.value = depth
  o.connect(g).connect(param)
  o.start(s.t + at)
  o.stop(s.t + at + dur)
}

// Syrena przeciwlotnicza: powolne wycie w górę i w dół, kilka rozstrojonych warstw, lekkie vibrato.
function airRaid(s, out, { at = 0, points, peak = 0.16 }) {
  const t0 = s.t + at
  const end = points[points.length - 1][0]
  const lp = s.ctx.createBiquadFilter()
  lp.type = 'lowpass'
  lp.frequency.value = 1900
  lp.Q.value = 2
  const g = s.ctx.createGain()
  g.connect(out)
  lp.connect(g)
  g.gain.setValueAtTime(0.0001, t0)
  g.gain.exponentialRampToValueAtTime(peak, t0 + 0.7)
  g.gain.setValueAtTime(peak, t0 + end - 1.2)
  g.gain.exponentialRampToValueAtTime(0.0001, t0 + end)
  ;[
    ['sawtooth', 1, 0],
    ['sawtooth', 1.006, 0],
    ['square', 0.5, 0.6],
    ['triangle', 2.01, -0.4],
  ].forEach(([type, ratio, gainDb]) => {
    const o = s.ctx.createOscillator()
    const og = s.ctx.createGain()
    o.type = type
    og.gain.value = 10 ** (gainDb / 20) * (type === 'square' ? 0.5 : 1)
    o.frequency.setValueAtTime(points[0][1] * ratio, t0)
    points.slice(1).forEach(([time, f]) => o.frequency.linearRampToValueAtTime(f * ratio, t0 + time))
    lfo(s, o.frequency, { at, dur: end, rate: 5.5, depth: 5 * ratio })
    o.connect(og).connect(lp)
    o.start(t0)
    o.stop(t0 + end + 0.05)
  })
  return at + end
}

// Grający akord / pad (rozstrojone pary oscylatorów, wolny atak).
function pad(s, out, { at = 0, notes, type = 'triangle', attack = 1.2, hold = 2, release = 2.5, peak = 0.06, cutoff = 1800 }) {
  const lp = s.ctx.createBiquadFilter()
  lp.type = 'lowpass'
  lp.frequency.value = cutoff
  lp.connect(out)
  return notes.reduce(
    (end, f) =>
      Math.max(
        end,
        osc(s, lp, { at, type, freq: f * 0.997, attack, hold, release, peak }),
        osc(s, lp, { at, type, freq: f * 1.003, attack, hold, release, peak })
      ),
    0
  )
}

// Melodia: lista [nuta Hz, start s, długość s] z miękkim atakiem i lekkim vibrato.
function melody(s, out, notes, { type = 'sine', peak = 0.12, vibrato = 0 } = {}) {
  return notes.reduce((end, [freq, at, dur]) => {
    const t0 = s.t + at
    const o = s.ctx.createOscillator()
    const g = s.ctx.createGain()
    o.type = type
    o.frequency.value = freq
    const len = envelope(g.gain, t0, { attack: 0.08, hold: dur * 0.5, release: dur * 0.8, peak })
    if (vibrato) lfo(s, o.frequency, { at, dur: len, rate: 4.5, depth: freq * vibrato })
    o.connect(g).connect(out)
    o.start(t0)
    o.stop(t0 + len + 0.05)
    return Math.max(end, at + len)
  }, 0)
}

// Wiatr: szum z wolno „oddychającym” filtrem.
function wind(s, out, { at = 0, dur = 5, peak = 0.08, from = 400, to = 900, q = 0.8 }) {
  return noise(s, out, { at, filter: 'bandpass', freq: from, freqEnd: to, q, attack: dur * 0.35, hold: dur * 0.25, release: dur * 0.4, peak })
}

/*
 * Przepisy efektów. `channel` decyduje o nakładaniu się:
 *  - 'cue'  zmiany faz i wydarzenia: nowy efekt wycisza poprzedni,
 *  - 'tick' odliczanie zegara (osobny kanał, nie przerywa efektu fazy),
 *  - 'ui'   kliknięcia, wejście gracza, karta.
 * `play(s, out, opts)` zwraca długość efektu w sekundach.
 */
const SFX_RECIPES = {
  uiClick: { channel: 'ui', play: (s, out) => relay(s, out, 0, 0.7, jitter(1)) },
  toggleOn: {
    channel: 'ui',
    play: (s, out) => {
      relay(s, out, 0, 0.8, jitter(1))
      return clank(s, out, 0.015, 0.12, 1.6)
    },
  },
  playerJoined: { channel: 'ui', play: (s, out) => radio(s, out, jitter(1)) },
  cardRevealed: { channel: 'ui', play: (s, out) => teletype(s, out, jitter(1)) },

  // Start gry / pierwszy dzień: otwarcie ciężkich drzwi bunkra – rygle, ciśnienie, zgrzyt zawiasów, powietrze z zewnątrz.
  gameStart: {
    channel: 'cue',
    play: (s, out) => {
      relay(s, out, 0, 0.6)
      clank(s, out, 0.12, 0.32, 1)
      clank(s, out, 0.3, 0.3, 0.9)
      clank(s, out, 0.48, 0.34, 0.8)
      hiss(s, out, 0.55, 1.3, 0.3, 500, 2600)
      hum(s, out, { at: 0.7, dur: 2.2, peak: 0.32, base: 34, baseEnd: 48, cutoff: 320 })
      noise(s, out, { at: 0.8, filter: 'bandpass', freq: 140, freqEnd: 330, q: 3, attack: 0.5, hold: 1, release: 0.7, peak: 0.35 })
      thud(s, out, 2.75, 1, 0.85)
      clank(s, out, 2.8, 0.25, 0.7)
      return wind(s, out, { at: 2.6, dur: 2.2, peak: 0.12, from: 500, to: 1100 })
    },
  },
  dayStart: { channel: 'cue', play: (s, out) => Math.max(relay(s, out), airlock(s, out, 0.08, 0.8)) },
  // Noc: syrena przeciwlotnicza (narastające wycie) nad niskim, dysonansowym buczeniem (tryton) i bicie serca.
  nightStart: {
    channel: 'cue',
    play: (s, out) => {
      const drone = s.ctx.createBiquadFilter()
      drone.type = 'lowpass'
      drone.frequency.value = 260
      drone.connect(out)
      osc(s, drone, { type: 'sawtooth', freq: 41.2, attack: 1.2, hold: 2.6, release: 1.4, peak: 0.28 })
      osc(s, drone, { type: 'sawtooth', freq: 58.3, attack: 1.6, hold: 2.2, release: 1.4, peak: 0.2 })
      noise(s, out, { filter: 'lowpass', freq: 110, attack: 1, hold: 2.5, release: 1.5, peak: 0.3 })
      const end = airRaid(s, echo(s, out, { time: 0.42, feedback: 0.3, wet: 0.35, cutoff: 1400 }), {
        points: [[0, 140], [1.7, 590], [2.4, 610], [3.7, 230], [4.4, 470], [5.2, 180]],
      })
      thud(s, out, 4.3, 0.7, 0.7)
      thud(s, out, 4.58, 0.55, 0.65)
      return end + 1.2
    },
  },
  morningHit: {
    channel: 'cue',
    play: (s, out) => {
      alarm(s, out, { cycles: 1, low: 196, high: 175, step: 0.42, peak: 0.28 })
      geiger(s, out, { at: 0.1, count: 14, spread: 0.9 })
      return thud(s, out, 0.95, 1)
    },
  },
  morningSafe: {
    channel: 'cue',
    play: (s, out) => {
      relay(s, out, 0)
      relay(s, out, 0.09, 0.35, 0.9)
      return Math.max(hum(s, out, { at: 0.1, dur: 1.4, peak: 0.16, base: 55 }), radio(s, out, 0.8, [880, 1320]))
    },
  },
  voteStart: {
    channel: 'cue',
    play: (s, out) => {
      return Math.max(
        hum(s, out, { dur: 2, peak: 0.18, base: 45 }),
        clank(s, out, 1.0, 0.3),
        alarm(s, out, { cycles: 1, low: 330, high: 440, step: 0.4 })
      )
    },
  },
  // Wygnanie: rozhermetyzowanie śluzy (syk powietrza) + ciężki cios zamykanych drzwi.
  exile: {
    channel: 'cue',
    play: (s, out) => {
      hiss(s, out, 0, 1.3, 0.4, 3200, 500)
      return Math.max(thud(s, out, 1.25, 1), clank(s, out, 1.3, 0.3, 0.7))
    },
  },
  timeUp: {
    channel: 'cue',
    play: (s, out) => {
      hum(s, out, { dur: 0.8, peak: 0.3, base: 70, baseEnd: 55, cutoff: 320 })
      return thud(s, out, 0.05, 0.6, 0.8)
    },
  },
  // Finał bez znanego wyniku: start reaktora / generatora i głęboki analogowy akord stabilizacji systemów.
  gameEnd: {
    channel: 'cue',
    play: (s, out) => {
      relay(s, out, 0)
      relay(s, out, 0.14, 0.4, 0.85)
      hum(s, out, { at: 0.2, dur: 2.6, peak: 0.3, base: 24, baseEnd: 55, cutoff: 700 })
      const lp = s.ctx.createBiquadFilter()
      lp.type = 'lowpass'
      lp.frequency.setValueAtTime(300, s.t + 1.5)
      lp.frequency.exponentialRampToValueAtTime(1600, s.t + 3)
      lp.connect(out)
      return [130.8, 196, 261.6, 329.6].reduce(
        (end, f) => Math.max(end, osc(s, lp, { at: 1.5, type: 'sawtooth', freq: jitter(f, 0.003), attack: 0.8, hold: 1, release: 1.6, peak: 0.07 })),
        0
      )
    },
  },
  // Wygrana ocalałych: spokojny, „otwarty świat” – wiatr, ciepły durowy pad, łagodna melodia pentatoniki, ptaki.
  gameEndWin: {
    channel: 'cue',
    play: (s, out) => {
      const space = echo(s, out, { time: 0.38, feedback: 0.4, wet: 0.45, cutoff: 3200 })
      wind(s, out, { dur: 7.5, peak: 0.07, from: 350, to: 800 })
      pad(s, space, { notes: [146.8, 220, 293.7, 370], attack: 1.8, hold: 3, release: 3, peak: 0.05, cutoff: 2400 })
      melody(s, space, [
        [587.3, 1.2, 0.7], [659.3, 1.75, 0.7], [740, 2.3, 0.9], [880, 3.0, 1.1],
        [740, 3.9, 0.7], [987.8, 4.5, 1.6],
      ], { type: 'sine', peak: 0.1 })
      ;[2.6, 2.75, 5.2, 5.32, 5.45].forEach((at) =>
        osc(s, space, { at, freq: jitter(2500, 0.1), freqEnd: jitter(3600, 0.1), attack: 0.01, release: 0.09, peak: 0.035 })
      )
      return 8.5
    },
  },
  // Przegrana: smutne, „wyjące” zakończenie – niski dron, molowy pad, opadająca melodia z vibrato, zawodzący wiatr.
  gameEndLose: {
    channel: 'cue',
    play: (s, out) => {
      const hall = echo(s, out, { time: 0.5, feedback: 0.45, wet: 0.5, cutoff: 1500 })
      const drone = s.ctx.createBiquadFilter()
      drone.type = 'lowpass'
      drone.frequency.value = 380
      drone.connect(out)
      osc(s, drone, { type: 'sawtooth', freq: 55, attack: 1.2, hold: 4.5, release: 2.5, peak: 0.22 })
      osc(s, drone, { type: 'sawtooth', freq: 55.4, attack: 1.2, hold: 4.5, release: 2.5, peak: 0.18 })
      pad(s, hall, { notes: [220, 261.6, 329.6], attack: 1.5, hold: 3.5, release: 3, peak: 0.045, cutoff: 1100 })
      melody(s, hall, [
        [440, 1.0, 1.0], [392, 2.0, 0.9], [349.2, 2.9, 1.1], [329.6, 4.0, 1.6], [293.7, 5.4, 1.3], [220, 6.5, 2.2],
      ], { type: 'triangle', peak: 0.11, vibrato: 0.012 })
      wind(s, out, { at: 0.5, dur: 7, peak: 0.09, from: 420, to: 300, q: 6 })
      return 10.6
    },
  },
  // Restart: spadek zasilania → rubilnik → ponowny rozruch sieci.
  restart: {
    channel: 'cue',
    play: (s, out) => {
      hum(s, out, { dur: 0.75, peak: 0.28, base: 60, baseEnd: 18 })
      clank(s, out, 0.85, 0.35, 0.75)
      thud(s, out, 0.9, 0.8)
      relay(s, out, 1.05)
      relay(s, out, 1.13, 0.4, 0.9)
      return hum(s, out, { at: 1.15, dur: 1.1, peak: 0.24, base: 20, baseEnd: 55 })
    },
  },
  // Odliczanie: coraz gęstsze trzaski Geigera (opts.intensity 1…10).
  tick: {
    channel: 'tick',
    play: (s, out, { intensity = 1 } = {}) => geiger(s, out, { count: 1 + intensity, spread: 0.85 }),
  },
  // Krytyczne sekundy: seria Geigera + stłumiony, niski impuls alarmu (bez ostrego pisku).
  tickCritical: {
    channel: 'tick',
    play: (s, out) => {
      geiger(s, out, { count: 10, spread: 0.6 })
      return osc(s, out, { freq: jitter(72), freqEnd: 60, attack: 0.02, hold: 0.08, release: 0.25, peak: 0.6 })
    },
  },
}

function makeNoiseBuffer(ctx) {
  const buffer = ctx.createBuffer(1, ctx.sampleRate * 2, ctx.sampleRate)
  const data = buffer.getChannelData(0)
  for (let i = 0; i < data.length; i++) data[i] = Math.random() * 2 - 1
  return buffer
}

function makeDriveCurve() {
  const curve = new Float32Array(1024)
  for (let i = 0; i < curve.length; i++) {
    const x = (i / (curve.length - 1)) * 2 - 1
    curve[i] = Math.tanh(2.2 * x)
  }
  return curve
}

export function createSfxEngine() {
  let ctx = null
  let master = null
  let shared = null // { noise, drive }
  const samples = new Map() // nazwa → AudioBuffer
  const active = new Map() // kanał → { bus, timeoutId }
  const lastPlayed = new Map()

  const release = (channel, fade) => {
    const entry = active.get(channel)
    if (!entry) return
    active.delete(channel)
    clearTimeout(entry.timeoutId)
    if (fade && ctx) {
      const t = ctx.currentTime
      entry.bus.gain.cancelScheduledValues(t)
      entry.bus.gain.setValueAtTime(entry.bus.gain.value, t)
      entry.bus.gain.linearRampToValueAtTime(0, t + STOP_FADE_S)
      setTimeout(() => entry.bus.disconnect(), STOP_FADE_S * 1000 + 30)
    } else {
      entry.bus.disconnect()
    }
  }

  async function loadSamples(audioCtx) {
    await Promise.all(
      Object.entries(SAMPLE_URLS)
        .filter(([name]) => SFX_RECIPES[name])
        .map(async ([name, url]) => {
          try {
            const data = await fetch(url).then((r) => r.arrayBuffer())
            const buffer = await audioCtx.decodeAudioData(data)
            if (ctx === audioCtx) samples.set(name, buffer)
          } catch (err) {
            console.warn(`SFX: nie udało się wczytać ${url}, zostaje synteza.`, err)
          }
        })
    )
  }

  function playSample(name, bus) {
    const src = ctx.createBufferSource()
    src.buffer = samples.get(name)
    src.playbackRate.value = SFX_RECIPES[name].channel === 'cue' ? 1 : jitter(1)
    src.connect(bus)
    src.start()
    return src.buffer.duration / src.playbackRate.value
  }

  return {
    // Wywoływane przy pierwszej interakcji użytkownika (polityka autoodtwarzania przeglądarek).
    unlock() {
      const AudioCtx = window.AudioContext || window.webkitAudioContext
      if (!AudioCtx) return false
      if (!ctx) {
        ctx = new AudioCtx()
        const comp = ctx.createDynamicsCompressor()
        comp.threshold.value = -18
        comp.knee.value = 12
        comp.ratio.value = 4
        comp.attack.value = 0.003
        comp.release.value = 0.25
        master = ctx.createGain()
        master.gain.value = MASTER_VOLUME
        master.connect(comp).connect(ctx.destination)
        shared = { noise: makeNoiseBuffer(ctx), drive: makeDriveCurve() }
        loadSamples(ctx)
      }
      if (ctx.state === 'suspended') ctx.resume().catch(() => {})
      return true
    },

    play(name, opts) {
      const recipe = SFX_RECIPES[name]
      if (!recipe || !ctx || ctx.state !== 'running') return false

      const now = performance.now()
      if (now - (lastPlayed.get(name) ?? -Infinity) < DUPLICATE_WINDOW_MS) return false
      lastPlayed.set(name, now)

      release(recipe.channel, true)
      const bus = ctx.createGain()
      bus.connect(master)
      const duration = samples.has(name)
        ? playSample(name, bus)
        : recipe.play({ ctx, t: ctx.currentTime + 0.01, ...shared }, bus, opts)
      const timeoutId = setTimeout(() => {
        if (active.get(recipe.channel)?.bus === bus) release(recipe.channel, false)
      }, (duration + 0.3) * 1000)
      active.set(recipe.channel, { bus, timeoutId })
      return true
    },

    stopAll() {
      for (const channel of [...active.keys()]) release(channel, true)
    },

    dispose() {
      for (const channel of [...active.keys()]) release(channel, false)
      lastPlayed.clear()
      samples.clear()
      if (ctx) ctx.close().catch(() => {})
      ctx = null
      master = null
      shared = null
    },
  }
}
