import { Component } from '@angular/core'
import { SimplebarAngularModule } from 'simplebar-angular'
import { Menu } from './components/app-menu'
import { UserProfileSettings } from './components/user-profile-settings'

import { RouterLink } from '@angular/router'
import { OnHoverToggler } from './components/on-hover-toggler'

@Component({
  selector: 'app-sidenav',
  imports: [SimplebarAngularModule, Menu, UserProfileSettings, RouterLink, OnHoverToggler],
  template: `
    <aside id="app-menu" class="app-menu">
      <a routerLink="/" class="logo-box">
        <!-- Light Brand Logo -->
        <span class="logo logo-light">
          <span class="logo-lg">
            <img src="assets/images/logo.png" alt="logo" />
          </span>
          <span class="logo-sm">
            <img src="assets/images/logo-sm.png" alt="small logo" />
          </span>
        </span>

        <!-- Dark Brand Logo -->
        <span class="logo logo-dark">
          <span class="logo-lg">
            <img src="assets/images/logo-black.png" alt="dark logo" />
          </span>
          <span class="logo-sm">
            <img src="assets/images/logo-sm.png" alt="small logo" />
          </span>
        </span>
      </a>

      <!-- Sidenav Menu Toggle Button -->
      <on-hover-toggler />

      <!-- Sidenav Menu Item Link -->
      <div class="relative min-h-0 grow">
        <ngx-simplebar class="size-full">
          <user-profile-settings />

          <div id="sidenav-menu">
            <app-menu />
          </div>
        </ngx-simplebar>
      </div>
    </aside>
  `,
  styles: ``,
})
export class Sidenav {}
