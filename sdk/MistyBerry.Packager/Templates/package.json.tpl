{
  "name": "__APP_ID__-web",
  "private": true,
  "type": "module",
  "packageManager": "pnpm@10.26.0",
  "scripts": {
    "dev": "vite --strictPort",
    "build": "vue-tsc --noEmit && vite build"
  },
  "dependencies": {
    "@mistyberry/desktop-sdk": "file:vendor/__DESKTOP_SDK_ARCHIVE__",
    "vue": "^3.5.34"
  },
  "devDependencies": {
    "@vitejs/plugin-vue": "^6.0.1",
    "typescript": "~5.9.2",
    "vite": "^7.1.3",
    "vue-tsc": "^3.0.6"
  }
}
