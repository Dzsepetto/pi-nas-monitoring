
import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'
import { VitePWA } from 'vite-plugin-pwa'
import { readFileSync } from 'node:fs'

const packageJson = JSON.parse(readFileSync(new URL('./package.json', import.meta.url), 'utf8'))

const buildDate = new Date().toISOString()
const buildId = buildDate.replace(/\D/g, '')

const appVersion = {
    version: packageJson.version,
    buildId,
    buildDate
}

function versionPlugin() {
    return {
        name: 'app-version',
        apply: 'build',

        generateBundle() {
            this.emitFile({
                type: 'asset',
                fileName: 'version.json',
                source: JSON.stringify(appVersion, null, 4)
            })
        }
    }
}

export default defineConfig({
    define: {
        __APP_VERSION__: JSON.stringify(appVersion.version),
        __APP_BUILD_ID__: JSON.stringify(appVersion.buildId),
        __APP_BUILD_DATE__: JSON.stringify(appVersion.buildDate)
    },

    plugins: [
        react(),
        versionPlugin(),

        VitePWA({
            registerType: 'prompt',
            injectRegister: null,

            workbox: {
                cleanupOutdatedCaches: true,
                skipWaiting: false,
                clientsClaim: true,

                globPatterns: ['**/*.{js,css,html,ico,png,svg,webp,woff,woff2}'],
                globIgnores: ['**/version.json'],

                runtimeCaching: [
                    {
                        urlPattern: ({ url }) => url.pathname === '/version.json',
                        handler: 'NetworkOnly'
                    }
                ]
            },

            manifest: {
                name: 'Pi Admin',
                short_name: 'PiAdmin',
                start_url: '/',
                display: 'standalone',
                background_color: '#0f172a',
                theme_color: '#0f172a',

                icons: [
                    {
                        src: '/icon-192.png',
                        sizes: '192x192',
                        type: 'image/png'
                    },
                    {
                        src: '/icon-512.png',
                        sizes: '512x512',
                        type: 'image/png'
                    }
                ]
            }
        })
    ]
})
