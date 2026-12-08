import { Component, type ReactNode } from 'react'
import { reportClientError } from '../../api/error-report'
import { randomId } from '../../api/random-id'

interface State { reference?: string }

interface Props {
  children: ReactNode
  fallback: ReactNode | ((reference: string) => ReactNode)
}

/** Catches a crash while drawing a screen, reports it, and offers a way back instead of a blank page. */
export class ErrorBoundary extends Component<Props, State> {
  state: State = {}

  static getDerivedStateFromError(): State {
    return { reference: randomId() }
  }

  componentDidCatch(error: unknown) {
    reportClientError(error, this.state.reference)
  }

  render() {
    const { reference } = this.state
    if (!reference) return this.props.children
    return typeof this.props.fallback === 'function' ? this.props.fallback(reference) : this.props.fallback
  }
}
