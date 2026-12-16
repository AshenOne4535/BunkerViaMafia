import './GameOverPanel.css'

// Task 40: Panel po zakończeniu partii (faza Ended) na smartfonie gracza.
// Pozwala wrócić do poczekalni tego samego pokoju bez ponownego wpisywania kodu.
// Gdy Host uruchomi nową partię („Zagraj ponownie”, Task 37), telefon sam przejdzie do poczekalni / nowej karty.
export default function GameOverPanel({ roomCode, onBackToLobby }) {
  return (
    <section className="gameover" aria-labelledby="gameover-title">
      <p className="gameover__kicker">PROTOKÓŁ B-07 • KONIEC GRY</p>
      <h2 id="gameover-title" className="gameover__title">
        BRAMA BUNKRA ZAMKNIĘTA
      </h2>
      <p className="gameover__text">
        Partia w pokoju <strong>{roomCode}</strong> dobiegła końca. Wróć do poczekalni — gdy Host
        uruchomi nową partię, telefon sam przełączy się na nową kartę.
      </p>
      <button type="button" className="gameover__btn" onClick={() => onBackToLobby?.()}>
        WRÓĆ DO POCZEKALNI
      </button>
    </section>
  )
}
