import { NavLink } from 'react-router'

export interface TabLink { to: string; label: string; end?: boolean }

/** Tabs that are real pages: each is a link, and the indicator slides to the current one. */
export function TabLinks({ tabs, current, label }: { tabs: TabLink[]; current: string; label: string }) {
  const index = Math.max(0, tabs.findIndex((tab) => tab.to === current))
  return (
    <nav aria-label={label} className="ui-tabs ui-tablinks">
      {tabs.map((tab) => (
        <NavLink key={tab.to} to={tab.to} end={tab.end} className="ui-tab" aria-current={tab.to === current ? 'page' : undefined}>{tab.label}</NavLink>
      ))}
      <span className="ui-tab-indicator" aria-hidden="true" style={{ width: `${100 / tabs.length}%`, transform: `translateX(${index * 100}%)` }} />
    </nav>
  )
}
