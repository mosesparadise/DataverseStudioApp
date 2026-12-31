'use strict'
const {contextBridge, ipcRenderer} = require('electron')

if (process.isMainFrame && location.href === 'studio://viewer/index.html') {
    contextBridge.exposeInMainWorld('studioDesktop', {
        postMessage(message) {
            ipcRenderer.send('studio:request', message)
        },
        addEventListener(type, listener) {
            if (type !== 'message' || typeof listener !== 'function') return
            ipcRenderer.on('studio:response', (_event, data) => listener({data}))
        }
    })
}
