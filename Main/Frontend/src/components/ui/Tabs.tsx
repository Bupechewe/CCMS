import { useId, useRef } from 'react'
import type { KeyboardEvent } from 'react'

export interface TabItem { id: string; label: string }

/** Accessible tab list with a sliding indicator. The caller renders the panel with role="tabpanel". */
export function Tabs({ tabs, value, onChange, label }: { tabs: TabItem[]; value: string; onChange: (id: string) => void; label: string }) {
  const base = useId()
  const list = useRef<HTMLDivElement>(null)
  const index = Math.max(0, tabs.findIndex((tab) => tab.id === value))

  function move(event: KeyboardEvent, to: number) {
    event.preventDefault()
    const next = (to + tabs.length) % tabs.length
    onChange(tabs[next].id)
    list.current?.querySelectorAll<HTMLButtonElement>('[role="tab"]')[next]?.focus()
  }

  function onKeyDown(event: KeyboardEvent) {
    if (event.key === 'ArrowRight') move(event, index + 1)
    else if (event.key === 'ArrowLeft') move(event, index - 1)
    else if (event.key === 'Home') move(event, 0)
    else if (event.key === 'End') move(event, tabs.length - 1)
  }

  return (
    <div ref={list} className="ui-tabs" role="tablist" aria-label={label} onKeyDown={onKeyDown}>
      {tabs.map((tab) => (
        <button
          key={tab.id}
          id={`${base}-${tab.id}`}
          type="button"
          role="tab"
          aria-selected={tab.id === value}
          tabIndex={tab.id === value ? 0 : -1}
          className="ui-tab"
          onClick={() => onChange(tab.id)}
        >
          {tab.label}
        </button>
      ))}
      <span className="ui-tab-indicator" aria-hidden="true" style={{ width: `${100 / tabs.length}%`, transform: `translateX(${index * 100}%)` }} />
    </div>
  )
}
