import React from 'react'
import ReactDOM from 'react-dom/client'
import { RouterProvider } from 'react-router-dom'
import { router } from './router/router'
import { AuthProvider } from './contexts/AuthContext'
import { UpdateProvider } from './contexts/UpdateContext'
import './App.css'
import './i18n/i18n'
import './index.css'
import './utils/serviceWorker'

ReactDOM.createRoot(document.getElementById('root')).render(
    <React.StrictMode>
        <UpdateProvider>
            <AuthProvider>
                <RouterProvider router={router} />
            </AuthProvider>
        </UpdateProvider>
    </React.StrictMode>
)