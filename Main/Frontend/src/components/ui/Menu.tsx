import { useEffect, useId, useRef, useState } from 'react'
import type { ReactNode } from 'react'

export interface MenuAction { label: string; onSelect: () => void; icon?: ReactNode }

/**
 * Button that opens a short list of actions. Closes on Escape, outside click or choosing an action.
 * Escape and choosing an action hand the focus back to the button, so the keyboard keeps its place.
 */
export function Menu({ label, trigger, actions, heading }: { label: string; trigger: ReactNode; actions: MenuAction[]; heading?: ReactNode }) {
  const [open, setOpen] = useState(false)
  const root = useRef<HTMLDivElement>(null)
  const button = useRef<HTMLButtonElement>(null)
  const listId = useId()

  useEffect(() => {
    if (!open) return
    const onKey = (event: KeyboardEvent) => {
      if (event.key !== 'Escape') return
      setOpen(false)
      button.current?.focus()
    }
    const onClick = (event: MouseEvent) => { if (!root.current?.contains(event.target as Node)) setOpen(false) }
    document.addEventListener('keydown', onKey)
    document.addEventListener('mousedown', onClick)
    return () => { document.removeEventListener('keydown', onKey); document.removeEventListener('mousedown', onClick) }
  }, [open])

  return (
    <div className="ui-menu" ref={root}>
      <button ref={button} type="button" className="ui-button ui-button-secondary" aria-label={label} aria-expanded={open} aria-controls={open ? listId : undefined} onClick={() => setOpen((value) => !value)}>
        {trigger}
      </button>
      {open && (
        <div id={listId} className="ui-menu-list">
          {heading && <div className="ui-menu-heading">{heading}</div>}
          {actions.map((action) => (
            <button key={action.label} type="button" className="ui-menu-item" onClick={() => { setOpen(false); button.current?.focus(); action.onSelect() }}>
              {action.icon}{action.label}
            </button>
          ))}
        </div>
      )}
    </div>
  )
}
