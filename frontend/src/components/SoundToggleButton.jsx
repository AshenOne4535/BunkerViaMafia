import { useSound } from '../audio/SoundContext.jsx'

function SpeakerIcon({ muted }) {
  return (
    <svg
      width="16"
      height="16"
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
    >
      <path d="M11 5 6 9H2v6h4l5 4V5z" />
      {muted ? (
        <path d="m23 9-6 6M17 9l6 6" />
      ) : (
        <path d="M15.54 8.46a5 5 0 0 1 0 7.07M19.07 4.93a10 10 0 0 1 0 14.14" />
      )}
    </svg>
  )
}

// Task 39: szybki przełącznik „Dźwięk” w nagłówku TV w trakcie gry.
// Ten sam stan co przełącznik DŹWIĘK w ustawieniach lobby (SoundContext).
export default function SoundToggleButton() {
  const { enabled, unlocked, toggle } = useSound()
  const hint = enabled && !unlocked ? ' (kliknij dowolne miejsce, aby odblokować audio)' : ''
  const label = `${enabled ? 'Wyłącz' : 'Włącz'} efekty dźwiękowe${hint}`

  return (
    <button
      type="button"
      className={`theme-toggle-btn sound-toggle-btn${enabled ? '' : ' is-off'}`}
      onClick={toggle}
      title={label}
      aria-label={label}
      aria-pressed={enabled}
    >
      <SpeakerIcon muted={!enabled} />
      {enabled ? 'Dźwięk' : 'Wyciszony'}
    </button>
  )
}
