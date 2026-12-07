import { useEffect } from 'react'

/** Gives each page its own browser title, such as "Settings | CCMS". */
export function usePageTitle(title: string | undefined) {
  useEffect(() => {
    if (!title) return
    const previous = document.title
    document.title = `${title} | CCMS`
    return () => { document.title = previous }
  }, [title])
}
