import { Outlet, Link } from 'react-router-dom'
import { useAuth } from '../hooks/useAuth'
import './style/photosLayoutStyle.css'

function PhotosLayout() {
  const { logout } = useAuth()

  return (
    <main className="photos-app">
      <header className="photos-header">
        <Link to="/photos" className="photos-brand">
          Pi Photos
        </Link>

        <div className="photos-header-actions">
          <Link
            to="/dashboard"
            className="photos-header-button"
          >
            Pi Admin
          </Link>

          <button
            className="photos-header-button"
            onClick={logout}
          >
            Logout
          </button>
        </div>
      </header>

      <section className="photos-content">
        <Outlet />
      </section>
    </main>
  )
}

export default PhotosLayout