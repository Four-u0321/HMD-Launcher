'use strict';
const { contextBridge, ipcRenderer } = require('electron');

const progressListeners = new Set();
ipcRenderer.on('hmd:progress', (_event, payload) => {
  for (const fn of progressListeners) {
    try { fn(payload); } catch { /* ignore listener errors */ }
  }
});

contextBridge.exposeInMainWorld('hmdElectron', {
  info: () => ipcRenderer.invoke('hmd:info'),
  http: (req) => ipcRenderer.invoke('hmd:http', req),
  probe: (url) => ipcRenderer.invoke('hmd:probe', url),
  download: (payload) => ipcRenderer.invoke('hmd:download', payload),
  openExternal: (url) => ipcRenderer.invoke('hmd:openExternal', url),
  launchGame: (payload) => ipcRenderer.invoke('hmd:launchGame', payload),
  openOfficialLauncher: (payload) => ipcRenderer.invoke('hmd:openOfficialLauncher', payload),
  installMacLauncher: (payload) => ipcRenderer.invoke('hmd:installMacLauncher', payload),
  checkEnv: (settings) => ipcRenderer.invoke('hmd:checkEnv', settings),
  windowControl: (action) => ipcRenderer.invoke('hmd:windowControl', action),
  onDownloadProgress: (cb) => {
    if (typeof cb === 'function') progressListeners.add(cb);
  },
});