import { useCallback, useEffect, useState } from 'react'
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
import {
  clearStoredPlayerSession,
  fetchPlayerSession,
  leavePlayerSession,
  loadStoredPlayerSession,
  saveStoredPlayerSession,
  updateStoredPlayerGameFlag,
} from './api/playerSession.js'

const HOST_NAV = [
  { id: 'broadcast', label: 'TRANSMISJA LOKALNA', href: '/?host', live: true },
  { id: 'host', label: 'PANEL HOSTA', href: '/?host', current: true },
  ...(import.meta.env.DEV ? [{ id: 'phone', label: 'WIDOK TELEFONU', href: '/' }] : []),
]

// Ekran Hosta (TV): Lobby przed startem -> Widok Gry (Task 17, 18, 19, 20, 39)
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

  // Task 36: jednorazowy odczyt zapisanej sesji gracza z localStorage przy otwarciu / odświeżeniu strony
  const [storedCandidate] = useState(() => (!isHost ? loadStoredPlayerSession() : null))
  const [restoring, setRestoring] = useState(() => Boolean(storedCandidate))
  const [restoredSnapshot, setRestoredSnapshot] = useState(null)

  // Stan ekranu smartfona gracza (Task 11 -> Task 12 -> Task 15/16 -> Task 36/40)
  const [joined, setJoined] = useState(null)
  const [gameStarted, setGameStarted] = useState(false)
  const [afterGame, setAfterGame] = useState(false)

  useEffect(() => {
    if (!storedCandidate) return undefined
    let cancelled = false

    fetchPlayerSession(storedCandidate.roomCode, storedCandidate.playerId)
      .then((snapshot) => {
        if (cancelled) return
        const inGame = Boolean(snapshot.isGameStarted)
        saveStoredPlayerSession({
          roomCode: snapshot.roomCode,
          playerId: snapshot.playerId,
          nick: snapshot.nickname,
          wasInGame: inGame,
        })
        setRestoredSnapshot(snapshot)
        setJoined({
          code: snapshot.roomCode,
          nick: snapshot.nickname,
          player: { id: snapshot.playerId, nickname: snapshot.nickname },
        })
        setAfterGame(false)
        setGameStarted(inGame)
      })
      .catch((err) => {
        if (cancelled) return
        if (err?.notFound) {
          clearStoredPlayerSession()
        } else {
          // Przejściowy błąd sieci przy odświeżeniu: zachowujemy sesję, ekran sam ponowi połączenie
          setJoined({
            code: storedCandidate.roomCode,
            nick: storedCandidate.nick,
            player: { id: storedCandidate.playerId, nickname: storedCandidate.nick },
          })
          setGameStarted(Boolean(storedCandidate.wasInGame))
        }
      })
      .finally(() => {
        if (!cancelled) setRestoring(false)
      })

    return () => {
      cancelled = true
    }
  }, [storedCandidate])

  const handleJoined = useCallback((joinData) => {
    setRestoredSnapshot(null)
    setAfterGame(false)
    if (joinData?.code && joinData?.player?.id) {
      saveStoredPlayerSession({
        roomCode: joinData.code,
        playerId: joinData.player.id,
        nick: joinData.nick,
        wasInGame: false,
      })
    }
    setJoined(joinData)
  }, [])

  const handleGameStart = useCallback(() => {
    updateStoredPlayerGameFlag(true)
    setAfterGame(false)
    setGameStarted(true)
  }, [])

  const handleBackToLobby = useCallback(() => {
    updateStoredPlayerGameFlag(false)
    setRestoredSnapshot(null)
    setAfterGame(true)
    setGameStarted(false)
  }, [])

  const handleLeaveRoom = useCallback(async () => {
    const code = joined?.code
    const pid = joined?.player?.id
    setJoined(null)
    setGameStarted(false)
    setAfterGame(false)
    setRestoredSnapshot(null)
    await leavePlayerSession(code, pid)
  }, [joined])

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

      {restoring && (
        <main
          style={{
            flex: 1,
            display: 'flex',
            flexDirection: 'column',
            alignItems: 'center',
            justifyContent: 'center',
            gap: 10,
            padding: 24,
            textAlign: 'center',
            fontFamily: 'var(--font-head)',
          }}
        >
          <p style={{ fontSize: 15, letterSpacing: '0.15em', color: 'var(--lime)' }} role="status">
            PRZYWRACANIE SESJI…
          </p>
          <p style={{ fontFamily: 'var(--font-mono)', fontSize: 12, color: 'var(--muted)' }}>
            {storedCandidate?.nick} • POKÓJ {storedCandidate?.roomCode}
          </p>
        </main>
      )}

      {!restoring && !joined && <JoinForm onJoined={handleJoined} />}
      {!restoring && joined && !gameStarted && (
        <>
          <Waiting
            roomCode={joined.code}
            nick={joined.nick}
            playerId={joined.player?.id}
            afterGame={afterGame}
            onGameStart={handleGameStart}
            onLeaveRoom={handleLeaveRoom}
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
      {!restoring && joined && gameStarted && (
        <YourCard
          roomCode={joined.code}
          playerId={joined.player?.id}
          initialSession={restoredSnapshot}
          onBackToLobby={handleBackToLobby}
          onLeaveRoom={handleLeaveRoom}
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
