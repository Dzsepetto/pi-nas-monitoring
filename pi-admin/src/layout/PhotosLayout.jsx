import { useState, useEffect, useRef } from 'react'
import { Outlet, Link } from 'react-router-dom'
import { Menu, X, LogOut, LayoutDashboard, RefreshCw, Folder, Images } from 'lucide-react'
import { useAuth } from '../hooks/useAuth'
import { useAppUpdate } from '../hooks/useAppUpdate'
import './style/photosLayoutStyle.css'

function PhotosLayout() {
    const { logout } = useAuth()
    const [menuOpen, setMenuOpen] = useState(false)
    const [headerActions, setHeaderActions] = useState(null)
    const { frontendVersion, backendVersion, checking, updateAvailable, checkForUpdates } = useAppUpdate()
    const [viewMode, setViewMode] = useState('gallery')
    const menuRef = useRef(null)

    useEffect(() => {
        if (!menuOpen) return

        const handleOutsideClick = (event) => {
            if (!menuRef.current?.contains(event.target)) {
                setMenuOpen(false)
            }
        }

        const handleKeyDown = (event) => {
            if (event.key === 'Escape') {
                setMenuOpen(false)
            }
        }

        document.addEventListener('pointerdown', handleOutsideClick)
        document.addEventListener('keydown', handleKeyDown)

        return () => {
            document.removeEventListener('pointerdown', handleOutsideClick)
            document.removeEventListener('keydown', handleKeyDown)
        }
    }, [menuOpen])

    return (
        <main className="photos-app">
            <header className="photos-header">
                <Link to="/photos" className="photos-brand">
                    Pi Photos
                </Link>

                <div className="photos-view-switch" role="group" aria-label="Photo library view">
                    <button
                        type="button"
                        className={viewMode === 'folders' ? 'active' : ''}
                        onClick={() => setViewMode('folders')}
                        aria-pressed={viewMode === 'folders'}
                        aria-label="Folder view"
                    >
                        <Folder size={18} />
                        <span>Folders</span>
                    </button>

                    <button
                        type="button"
                        className={viewMode === 'gallery' ? 'active' : ''}
                        onClick={() => setViewMode('gallery')}
                        aria-pressed={viewMode === 'gallery'}
                        aria-label="Gallery view"
                    >
                        <Images size={18} />
                        <span>Gallery</span>
                    </button>
                </div>
                <div className="photos-header-actions">
                    <div ref={setHeaderActions} className="photos-header-page-actions" />

                    <div className="photos-menu" ref={menuRef}>
                        <button
                            type="button"
                            className="photos-menu-toggle"
                            onClick={() => setMenuOpen(previous => !previous)}
                            aria-label={menuOpen ? 'Close menu' : 'Open menu'}
                            aria-expanded={menuOpen}
                            aria-controls="photos-dropdown"
                        >
                            {menuOpen ? <X size={23} /> : <Menu size={23} />}
                        </button>

                        {menuOpen && (
                            <div id="photos-dropdown" className="photos-dropdown">
                                <Link
                                    to="/dashboard"
                                    className="photos-dropdown-item"
                                    onClick={() => setMenuOpen(false)}
                                >
                                    <LayoutDashboard size={19} />
                                    <span>Pi Admin</span>
                                </Link>

                                <div className="photos-dropdown-divider" />
                                <button
                                    type="button"
                                    className="photos-dropdown-item"
                                    disabled={checking}
                                    onClick={() => {
                                        setMenuOpen(false)
                                        checkForUpdates(true)
                                    }}
                                >
                                    <RefreshCw size={19} />
                                    <span>{checking ? 'Checking...' : 'Check for updates'}</span>
                                </button>
                                <button
                                    type="button"
                                    className="photos-dropdown-item photos-logout-button"
                                    onClick={() => {
                                        setMenuOpen(false)
                                        logout()
                                    }}
                                >
                                    <LogOut size={19} />
                                    <span>Logout</span>
                                </button>
                                <div className="photos-dropdown-divider" />

                                <div style={{ padding: '8px 12px', fontSize: '11px', color: '#86868b', lineHeight: 1.8 }}>
                                    <div>Frontend: v{frontendVersion.version}</div>
                                    <div>Backend: {backendVersion ? `v${backendVersion.version}` : 'Unavailable'}</div>

                                    {updateAvailable && (
                                        <div style={{ color: '#007aff' }}>
                                            Update available
                                        </div>
                                    )}
                                </div>
                            </div>
                        )}
                    </div>
                </div>
            </header>

            <section className="photos-content">
            <Outlet context={{ headerActions, viewMode, setViewMode }} />
            </section>
        </main>
    )
}

export default PhotosLayout