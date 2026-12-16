import { useCallback, useState } from 'react'
import { ThemeProvider } from './context/ThemeContext'
import { GameProvider, useGame } from './context/GameContext.jsx'
import JoinForm from './components/JoinForm'
import HostLobby from './components/HostLobby'
import HostGameView from './components/HostGameView.jsx'
import Waiting from './components/Waiting'
import YourCard from './components/YourCard'
import ThemeToggleButton from './components/ThemeToggleButton.jsx'
import SoundToggleButton from './components/SoundToggleButton.jsx'
import PhaseCurtain from './components/PhaseCurtain.jsx'
import { SoundProvider } from './audio/SoundContext.jsx'
import { useHostSfx } from './audio/useHostSfx.js'

const HOST_NAV = [
  { id: 'broadcast', label: 'TRANSMISJA LOKALNA', href: '/?host', live: true },
  { id: 'host', label: 'PANEL HOSTA', href: '/?host', current: true },
  ...(import.meta.env.DEV ? [{ id: 'phone', label: 'WIDOK TELEFONU', href: '/' }] : []),
]

// Ekran Hosta (TV): Lobby przed startem -> Widok Gry (Task 17, 18, 19, 20)
// Task 39: efekty dźwiękowe (useHostSfx) i plansza przejścia faz (PhaseCurtain) dla obu widoków.
function HostScreen() {
  const { phase, room, lobbyPlayers, connStatus, settings, startGame } = useGame()
  useHostSfx()

  return (
    <>
      {phase === 'lobby' ? (
        <HostLobby
          roomCode={room?.code ?? '....'}
          players={lobbyPlayers}
          connection={connStatus}
          qrSrc={room?.qrCodeBase64}
          joinUrl={room?.joinUrl}
          navItems={HOST_NAV}
          headerExtra={<ThemeToggleButton />}
          initialSettings={settings}
          onStart={startGame}
        />
      ) : (
        <HostGameView
          navItems={HOST_NAV}
          headerExtra={
            <>
              <SoundToggleButton />
              <ThemeToggleButton />
            </>
          }
          connection={connStatus}
        />
      )}
      <PhaseCurtain />
    </>
  )
}

function AppContent() {
  const isHost = new URLSearchParams(window.location.search).has('host')

  // Stan ekranu smartfona gracza (Task 11 -> Task 12 -> Task 15/16)
  const [joined, setJoined] = useState(null)
  const [gameStarted, setGameStarted] = useState(false)
  // Task 40: powrót do poczekalni po finale (ten sam pokój, bez ponownego wpisywania kodu)
  const [afterGame, setAfterGame] = useState(false)

  const handleGameStart = useCallback(() => {
    setAfterGame(false)
    setGameStarted(true)
  }, [])

  const handleBackToLobby = useCallback(() => {
    setAfterGame(true)
    setGameStarted(false)
  }, [])

  if (isHost) {
    return (
      <SoundProvider>
        <GameProvider>
          <HostScreen />
        </GameProvider>
      </SoundProvider>
    )
  }

  return (
    <div className="app">
      <header className="app-bar">
        {import.meta.env.DEV && (
          <a
            href="/?host"
            style={{ marginRight: 'auto', alignSelf: 'center', fontSize: 12, color: 'var(--muted)' }}
          >
            widok hosta →
          </a>
        )}
        <ThemeToggleButton />
      </header>

      {!joined && <JoinForm onJoined={setJoined} />}
      {joined && !gameStarted && (
        <>
          <Waiting
            roomCode={joined.code}
            nick={joined.nick}
            playerId={joined.player?.id}
            afterGame={afterGame}
            onGameStart={handleGameStart}
          />
          {import.meta.env.DEV && (
            <button
              type="button"
              onClick={handleGameStart}
              style={{ margin: '0 auto 12px', fontSize: 12, color: 'var(--muted)', background: 'none', border: 0, cursor: 'pointer' }}
            >
              [dev] symuluj start gry →
            </button>
          )}
        </>
      )}
      {joined && gameStarted && (
        <YourCard
          roomCode={joined.code}
          playerId={joined.player?.id}
          onBackToLobby={handleBackToLobby}
        />
      )}
    </div>
  )
}

function App() {
  return (
    <ThemeProvider>
      <AppContent />
    </ThemeProvider>
  )
}

export default App
