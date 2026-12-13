import { bootstrapApplication } from '@angular/platform-browser';
import { isDevMode } from '@angular/core';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { AppComponent } from './app/app.component';

bootstrapApplication(AppComponent, { providers: [provideHttpClient(withInterceptors([(request, next) => next(request.clone({ withCredentials: true }))]))] })
  .then(() => {
    if (!isDevMode() && 'serviceWorker' in navigator && window.isSecureContext) {
      void navigator.serviceWorker.register('/service-worker.js', { scope: '/' })
        .catch(error => console.warn('PWA service worker registration failed.', error));
    }
  })
  .catch(error => console.error(error));
