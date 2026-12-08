import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import '@fontsource-variable/inter'
import '../styles/index.css'
import App from './App.tsx'
import { ErrorBoundary } from '../components/ui'

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <ErrorBoundary fallback={(reference) => <main style={{ padding: '3rem 1rem', textAlign: 'center' }}><h1>Something went wrong</h1><p>Reload the page to continue.</p><p><small>Reference: {reference}</small></p><button type="button" onClick={() => window.location.reload()}>Reload page</button></main>}>
      <App />
    </ErrorBoundary>
  </StrictMode>,
)
