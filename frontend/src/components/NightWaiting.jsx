import './NightWaiting.css'

// Task 27: ekran oczekiwania Ocalałego – w nocy nie ma akcji, czeka na poranek.
export default function NightWaiting({ day, timeLeft }) {
  return (
    <section className="nightwait" aria-labelledby="nightwait-title" role="status" aria-live="polite">
      <span className="nightwait__moon" aria-hidden="true">
        <svg width="44" height="44" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round">
          <path d="M21 12.79A9 9 0 1 1 11.21 3 7 7 0 0 0 21 12.79z" />
        </svg>
      </span>
      <p className="nightwait__kicker">NOC {day}</p>
      <h2 id="nightwait-title" className="nightwait__title">
        ZAMKNIJ OCZY I CZEKAJ
      </h2>
      <p className="nightwait__text">
        Tej nocy nie masz żadnej akcji. W tym czasie Zdrajca, Lekarz i Naukowiec wybierają swoje
        cele. Nie pokazuj nikomu tego ekranu – poranek zacznie się na ekranie głównym.
      </p>
      <p className="nightwait__timer">
        DO PORANKA: <strong>{timeLeft}</strong>
      </p>
    </section>
  )
}
