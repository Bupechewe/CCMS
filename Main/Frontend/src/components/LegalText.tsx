/** Plain text with "## " headings and blank lines between paragraphs. Never treated as HTML. */
export function LegalText({ body, headingLevel = 2 }: { body: string; headingLevel?: 2 | 3 }) {
  const Heading = headingLevel === 2 ? 'h2' : 'h3'
  return (
    <div className="legal-text">
      {body.replaceAll('\r', '').split(/\n{2,}/).filter((block) => block.trim()).map((block, index) => {
        const [first, ...rest] = block.trim().split('\n')
        if (!first.startsWith('## ')) return <p key={index}>{block.trim()}</p>
        return (
          <div key={index}>
            <Heading>{first.slice(3)}</Heading>
            {rest.length > 0 && <p>{rest.join('\n')}</p>}
          </div>
        )
      })}
    </div>
  )
}
