// A complete, disposable copy of CCMS on this computer: a new database, the real API, the web application and a
// local mail catcher. Everything it makes is removed again. It never reads the developer's own settings.
//
// As a module:  const stack = await startStack(); ... await stack.stop()
// By hand:      node e2e-real/stack.mjs <state-file> [--preview]
//               Runs until a file called <state-file>.stop appears.
import { spawn, spawnSync } from 'node:child_process'
import { randomBytes } from 'node:crypto'
import { existsSync, mkdirSync, mkdtempSync, openSync, rmSync, writeFileSync } from 'node:fs'
import net from 'node:net'
import { tmpdir } from 'node:os'
import path from 'node:path'
import { fileURLToPath, pathToFileURL } from 'node:url'

const frontend = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..')
const backend = path.resolve(frontend, '..', 'Backend')
const apiProject = path.join(backend, 'ComplaintManagement.Api')
const sqlServer = process.env.CCMS_TEST_SQLSERVER || '.\\SQLEXPRESS'
// Only a database with this shape of name is ever created or dropped here.
const databaseName = /^CCMS_E2E_\d+_[0-9a-f]{8}$/

function run(command, args, options = {}) {
  const result = spawnSync(command, args, { encoding: 'utf8', ...options })
  if (result.status !== 0)
    throw new Error(`${command} ${args[0]} failed:\n${result.error?.message ?? ''}${result.stdout ?? ''}${result.stderr ?? ''}`)
  return result.stdout
}

export function sql(query, database = 'master') {
  return run('sqlcmd', ['-S', sqlServer, '-E', '-C', '-b', '-d', database, '-h', '-1', '-W', '-Q', `SET NOCOUNT ON; ${query}`])
}

function createDatabase(name) {
  if (!databaseName.test(name)) throw new Error('Refusing to create an unexpected database name.')
  sql(`CREATE DATABASE [${name}]`)
}

function dropDatabase(name) {
  if (!databaseName.test(name)) throw new Error('Refusing to drop an unexpected database name.')
  sql(`IF DB_ID('${name}') IS NOT NULL BEGIN ALTER DATABASE [${name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [${name}]; END`)
}

const freePort = () => new Promise((resolve, reject) => {
  const server = net.createServer()
  server.once('error', reject)
  server.listen(0, () => {
    const { port } = server.address()
    server.close(() => resolve(port))
  })
})

/** Accepts mail without encryption or sign-in and writes each message to a file. Nothing leaves this computer. */
function startMailCatcher(folder) {
  let count = 0
  const sockets = new Set()
  const server = net.createServer((socket) => {
    sockets.add(socket)
    socket.on('close', () => sockets.delete(socket))
    socket.on('error', () => {})
    socket.setEncoding('latin1')
    let buffer = ''
    let data = false
    let recipients = []
    const reply = (line) => socket.write(`${line}\r\n`)
    reply('220 mail catcher')
    socket.on('data', (chunk) => {
      buffer += chunk
      for (;;) {
        const end = buffer.indexOf(data ? '\r\n.\r\n' : '\r\n')
        if (end < 0) return
        const part = buffer.slice(0, end)
        buffer = buffer.slice(end + (data ? 5 : 2))
        if (data) {
          data = false
          const message = parseMessage(part.replace(/^\.\./gm, '.'))
          writeFileSync(path.join(folder, `${String(++count).padStart(5, '0')}.json`), JSON.stringify({ recipients, ...message }))
          recipients = []
          reply('250 stored')
        } else if (/^(EHLO|HELO)/i.test(part)) reply('250 mail catcher')
        else if (/^RCPT TO:/i.test(part)) { recipients.push(part.replace(/^RCPT TO:\s*<?([^>]*)>?.*$/i, '$1').toLowerCase()); reply('250 ok') }
        else if (/^DATA/i.test(part)) { data = true; reply('354 go on') }
        else if (/^QUIT/i.test(part)) { reply('221 bye'); socket.end() }
        else reply('250 ok')
      }
    })
  })
  return new Promise((resolve) => server.listen(0, '127.0.0.1', () => resolve({
    port: server.address().port,
    stop: () => new Promise((done) => { sockets.forEach((s) => s.destroy()); server.close(done) }),
  })))
}

function parseMessage(raw) {
  const split = raw.indexOf('\r\n\r\n')
  const headers = raw.slice(0, split).replace(/\r\n[ \t]+/g, ' ')
  let body = raw.slice(split + 4)
  const encoding = /^Content-Transfer-Encoding:\s*(\S+)/im.exec(headers)?.[1]?.toLowerCase()
  if (encoding === 'base64') body = Buffer.from(body, 'base64').toString('utf8')
  else if (encoding === 'quoted-printable')
    body = Buffer.from(body.replace(/=\r\n/g, '').replace(/=([0-9A-F]{2})/gi, (_, hex) => String.fromCharCode(parseInt(hex, 16))), 'latin1').toString('utf8')
  return { subject: /^Subject:\s*(.*)$/im.exec(headers)?.[1] ?? '', html: body }
}

async function waitForHealth(url, child) {
  for (let attempt = 0; attempt < 120; attempt++) {
    if (child.exitCode !== null) throw new Error('The API stopped while starting. See api.log in the temporary folder.')
    try {
      if ((await fetch(`${url}/api/health`)).ok) return
    } catch { /* not listening yet */ }
    await new Promise((resolve) => setTimeout(resolve, 500))
  }
  throw new Error('The API did not become healthy.')
}

/** @param {{ preview?: boolean }} [options] preview serves a production build instead of the development server. */
export async function startStack({ preview = false } = {}) {
  const root = mkdtempSync(path.join(tmpdir(), 'ccms-stack-'))
  const folders = Object.fromEntries(['mail', 'attachments', 'keys', 'logs', 'web'].map((name) => {
    const folder = path.join(root, name)
    mkdirSync(folder)
    return [name, folder]
  }))
  const database = `CCMS_E2E_${Date.now()}_${randomBytes(4).toString('hex')}`
  const cleanups = []
  async function stop() {
    for (const cleanup of cleanups.splice(0).reverse()) {
      try { await cleanup() } catch (error) { console.warn(`Cleanup: ${error.message}`) }
    }
  }

  try {
    const mail = await startMailCatcher(folders.mail)
    cleanups.push(() => rmSync(root, { recursive: true, force: true, maxRetries: 10, retryDelay: 200 }))
    cleanups.push(mail.stop)

    const apiPort = await freePort()
    const webPort = await freePort()
    const apiUrl = `http://localhost:${apiPort}`
    const webUrl = `http://localhost:${webPort}`
    const connection = `Server=${sqlServer};Database=${database};Integrated Security=True;TrustServerCertificate=True`
    const adminEmail = 'platform.admin@example.invalid'
    // Made for this run only, and never printed.
    const adminPassword = `Start-${randomBytes(12).toString('base64url')}-1a`

    // Not "Development", so the developer's appsettings.Development.json and user secrets are never read.
    const env = {
      ...process.env,
      ASPNETCORE_ENVIRONMENT: 'Throwaway',
      DOTNET_ENVIRONMENT: 'Throwaway',
      ASPNETCORE_URLS: apiUrl,
      ConnectionStrings__ComplaintDatabase: connection,
      Jwt__SigningKey: randomBytes(48).toString('base64'),
      Jwt__Issuer: 'CCMS.Throwaway',
      Jwt__Audience: 'CCMS.Throwaway.Web',
      Security__CodeHashKey: randomBytes(32).toString('base64'),
      Email__SmtpHost: '127.0.0.1',
      Email__SmtpPort: String(mail.port),
      Email__SecurityMode: 'None',
      Email__SenderEmail: 'no-reply@example.invalid',
      Email__SenderName: 'CCMS',
      Email__VerificationBaseUrl: webUrl,
      NotificationDelivery__Enabled: 'true',
      PlatformAdmin__Email: adminEmail,
      PlatformAdmin__FullName: 'Platform Administrator',
      PlatformAdmin__Password: adminPassword,
      AttachmentStorage__RootPath: folders.attachments,
      DataProtection__KeyStore: 'Folder',
      DataProtection__KeyPath: folders.keys,
      LogFiles__Path: path.join(folders.logs, 'ccms-.log'),
    }

    run('dotnet', ['build', apiProject, '-c', 'Release', '--nologo', '-v', 'q'])
    createDatabase(database)
    cleanups.push(() => dropDatabase(database))
    run('dotnet', ['ef', 'database', 'update', '--no-build', '--configuration', 'Release',
      '--project', path.join(backend, 'ComplaintManagement.Infrastructure'), '--startup-project', apiProject,
      '--connection', connection], { env })

    const output = path.join(apiProject, 'bin', 'Release', 'net11.0')
    const log = openSync(path.join(root, 'api.log'), 'a')
    const api = spawn('dotnet', [path.join(output, 'ComplaintManagement.Api.dll')],
      { cwd: output, env, stdio: ['ignore', log, log] })
    cleanups.push(() => new Promise((resolve) => {
      if (api.exitCode !== null) return resolve()
      api.once('exit', resolve)
      api.kill()
    }))
    await waitForHealth(apiUrl, api)

    const vite = await import('vite')
    const proxy = { '/api': { target: apiUrl, changeOrigin: false, ws: true } }
    const shared = { root: frontend, configFile: path.join(frontend, 'vite.config.ts'), logLevel: 'error' }
    if (preview) {
      const build = { outDir: folders.web, emptyOutDir: true }
      await vite.build({ ...shared, build })
      const server = await vite.preview({ ...shared, build, preview: { port: webPort, strictPort: true, host: 'localhost', proxy } })
      cleanups.push(() => new Promise((resolve) => server.httpServer.close(resolve)))
    } else {
      const server = await vite.createServer({ ...shared, server: { port: webPort, strictPort: true, host: 'localhost', proxy } })
      await server.listen()
      cleanups.push(() => server.close())
    }

    return { webUrl, apiUrl, database, adminEmail, adminPassword, mailFolder: folders.mail, root, stop }
  } catch (error) {
    await stop()
    throw error
  }
}

if (process.argv[1] && import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href) {
  const [stateFile] = process.argv.slice(2).filter((argument) => !argument.startsWith('--'))
  if (!stateFile) throw new Error('Usage: node e2e-real/stack.mjs <state-file> [--preview]')
  const { stop, ...state } = await startStack({ preview: process.argv.includes('--preview') })
  writeFileSync(stateFile, JSON.stringify(state, null, 2))
  console.log(`Running at ${state.webUrl} (API ${state.apiUrl}, database ${state.database}).`)
  while (!existsSync(`${stateFile}.stop`)) await new Promise((resolve) => setTimeout(resolve, 1000))
  await stop()
  rmSync(stateFile, { force: true })
  rmSync(`${stateFile}.stop`, { force: true })
  process.exit(0)
}
