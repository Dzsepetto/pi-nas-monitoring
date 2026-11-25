import { useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { loginRequest } from '../api/authApi'
import { useAuth } from '../hooks/useAuth'
import './style/loginPage.css'

const applications = [
  {
    id: 'admin',
    name: 'Pi Admin',
    description: 'System management',
    icon: '⚙️',
    path: '/dashboard'
  },
  {
    id: 'photos',
    name: 'Pi Photos',
    description: 'Photo library',
    icon: '🖼️',
    path: '/photos'
  }
]

function LoginPage() {
  const navigate = useNavigate()
  const { login } = useAuth()

  const [username, setUsername] = useState('')
  const [selectedApp, setSelectedApp] = useState('admin')
  const [loginLoading, setLoginLoading] = useState(false)
  const [error, setError] = useState(null)

  async function handleLogin(e) {
    e.preventDefault()

    try {
      setLoginLoading(true)
      setError(null)

      const data = await loginRequest(username)

      login(data.token)

      const application = applications.find(
        (app) => app.id === selectedApp
      )

      navigate(application.path, { replace: true })
    } catch (err) {
      setError(err.message)
    } finally {
      setLoginLoading(false)
    }
  }

  return (
    <main className="login-page">
      <section className="login-card">
        <h1>Pi NAS</h1>
        <p>Jelentkezz be a Raspberry Pi felülethez.</p>

        <form onSubmit={handleLogin}>
          <input
            type="text"
            value={username}
            placeholder="Felhasználónév"
            onChange={(e) => setUsername(e.target.value)}
          />

          <div className="application-selector">
            {applications.map((app) => (
              <button
                key={app.id}
                type="button"
                className={`application-option ${
                  selectedApp === app.id ? 'selected' : ''
                }`}
                onClick={() => setSelectedApp(app.id)}
                aria-pressed={selectedApp === app.id}
              >
                <span className="application-icon">
                  {app.icon}
                </span>

                <span className="application-name">
                  {app.name}
                </span>

                <span className="application-description">
                  {app.description}
                </span>
              </button>
            ))}
          </div>

          <button
            type="submit"
            className="login-submit"
            disabled={loginLoading || !username.trim()}
          >
            {loginLoading ? 'Belépés...' : 'Belépés'}
          </button>
        </form>

        {error && (
          <div className="login-error">{error}</div>
        )}
      </section>
    </main>
  )
}

export default LoginPage