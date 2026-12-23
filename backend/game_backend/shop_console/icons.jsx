import React from 'react'

const paths={
  sun:'M17 12a5 5 0 1 1-10 0 5 5 0 1 1 10 0 M12 2v2m0 16v2M2 12h2m16 0h2M5 5l1.5 1.5m11 11L19 19M5 19l1.5-1.5m11-11L19 5',
  moon:'M21 13A9 9 0 1 1 11 3a7 7 0 0 0 10 10Z',
  gem:'M6 4h12l4 6-10 11L2 10z M2 10h20 M9 4l-2 6 5 11 5-11-2-6',
  offers:'M3 3l4 1 11 12-2 2L4 7z M14 20l6-6 M17 17l4 4 M3 21l4-4 M4 14l6 6 M14 8l3-4 4-1-1 4-4 4 M6 16l3-3',
  weapons:'M3 5h4m4 0h10M3 12h10m4 0h4M3 19h4m4 0h10 M11 5a2 2 0 1 1-4 0 2 2 0 1 1 4 0 M17 12a2 2 0 1 1-4 0 2 2 0 1 1 4 0 M11 19a2 2 0 1 1-4 0 2 2 0 1 1 4 0',
  prestige:'M3 6l5 5 4-7 4 7 5-5-2 11H5z M6 20h12',
  energy:'M14 2 4 14h7l-1 8 10-12h-7z',
  case:'M3 10V8a4 4 0 0 1 4-4h10a4 4 0 0 1 4 4v10a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z M3 11h7m4 0h7 M10 10h4v4h-4z M7 4v16 M17 4v16',
  chart:'M4 20v-7h3v7zm7 0V4h3v16zm7 0V9h3v11z',
  check:'M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0 M8 12l3 3 5-6',
  info:'M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0 M12 11v5m0-9v.5',
  exit:'M10 4H5a1 1 0 0 0-1 1v14a1 1 0 0 0 1 1h5 M10 12h11m-5-5 5 5-5 5',
  refresh:'M20 5v5h-5 M4 19v-5h5 M20 10a8.3 8.3 0 0 0-15-3 M4 14a8.3 8.3 0 0 0 15 3',
  publish:'M12 16V3m-5 5 5-5 5 5 M4 14v5a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-5',
  trash:'M3 6h18 M9 6V3h6v3 M6 6l1 15h10l1-15 M10 10v7m4-7v7',
  plus:'M12 5v14M5 12h14',
  close:'M6 6l12 12M6 18 18 6',
  server:'M3 4h18v6H3z M3 14h18v6H3z M7 7h1m-1 10h1'
}
export function Icon({name}) {
  return <svg className="icon" viewBox="0 0 24 24" fill="none" stroke="currentColor"
    strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
    <path d={paths[name]}/>
  </svg>
}
