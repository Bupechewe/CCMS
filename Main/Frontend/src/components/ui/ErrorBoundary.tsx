import { Component, type ReactNode } from 'react'

interface State { failed: boolean }

/** Catches a crash while drawing a screen and offers a way back instead of a blank page. */
export class ErrorBoundary extends Component<{ children: ReactNode; fallback: ReactNode }, State> {
  state: State = { failed: false }

  static getDerivedStateFromError(): State {
    return { failed: true }
  }

  render() {
    return this.state.failed ? this.props.fallback : this.props.children
  }
}
