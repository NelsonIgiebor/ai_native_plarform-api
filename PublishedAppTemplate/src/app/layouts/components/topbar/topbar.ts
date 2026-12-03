import { Component } from '@angular/core'
import { SearchBox } from './components/search-box'

import { MegamenuHeader } from './components/megamenu-header'

import { LanguageSelector } from './components/language-selector'
import { MegamenuApps } from './components/megamenu-apps'
import { NotificationDropdownAlert } from './components/notification-dropdown-alert'
import { SimpleMessagesDropdown } from './components/simple-messages-dropdown'

import { CustomizerToggler } from './components/customizer-toggler'
import { FullscreenToggler } from './components/fullscreen-toggler'
import { MonochromeToggler } from './components/monochrome-toggler'
import { ThemeToggler } from './components/theme-toggler'

import { RouterLink } from '@angular/router'
import { MenuToggler } from './components/menu-toggler'

import { AppsDropdownRounded } from './components/apps-dropdown-rounded'

import { SimpleUserDropdown } from './components/simple-user-dropdown'

@Component({
  selector: 'app-topbar',
  imports: [SearchBox, MegamenuHeader, MegamenuApps, LanguageSelector, SimpleMessagesDropdown, NotificationDropdownAlert, FullscreenToggler, CustomizerToggler, ThemeToggler, MonochromeToggler, MenuToggler, RouterLink, AppsDropdownRounded, SimpleUserDropdown],
  template: `
    <header class="app-header">
      <div class="container-fluid flex items-center justify-between">
        <div class="flex items-center gap-2.5">
          <!-- Sidenav Menu Brand Logo -->
          <div class="logo-topbar">
            <a routerLink="/" class="logo-box sticky min-h-(--topbar-height) top-0 flex items-center justify-start backdrop-blur-xs">
              <!-- Light Brand Logo -->
              <div class="logo-light">
                <img src="assets/images/logo.png" class="logo-lg h-6" alt="Light logo" />
                <img src="assets/images/logo-sm.png" class="logo-sm h-6" alt="Small logo" />
              </div>

              <!-- Dark Brand Logo -->
              <div class="logo-dark">
                <img src="assets/images/logo-black.png" class="logo-lg h-6" alt="Dark logo" />
                <img src="assets/images/logo-sm.png" class="logo-sm h-6" alt="Small logo" />
              </div>
            </a>
          </div>

          <menu-toggler />

          <search-box />

          <megamenu-header />

          <megamenu-apps />
        </div>

        <div class="flex items-center gap-2.5">
          <theme-toggler />

          <apps-dropdown-rounded />

          <simple-messages-dropdown />

          <notification-dropdown-alert />

          <fullscreen-toggler />

          <monochrome-toggler />

          <customizer-toggler />

          <language-selector />

          <simple-user-dropdown />
        </div>
      </div>
    </header>
  `,
  styles: ``,
})
export class Topbar {}
