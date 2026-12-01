import{c as ze,i as nt,s as ye,t as Ae}from"./chunk-COYqPZuk.js";import{i as w,n as b,r as h}from"./chunk-lki38aZQ.js";import{a as at,i as Nt}from"./chunk-728dRpx3.js";import{c as Yt,i as Pr,n as Ba,o as Ta}from"./chunk-rEXZr8D-.js";import{t as Vt}from"./chunk-BLQxRHW6.js";import{n as gt,r as zt}from"./chunk-DKd-zXa4.js";import{S as vt,c as M,d as Xt,h as bt,n as De,p as _t,t as B}from"./chunk-CJEivNJF.js";import{f as yt,i as ae,n as Oe,t as Ee}from"./chunk-CcN9obuM.js";import{r as Mt,u as rt}from"./chunk-C_TcHXqu.js";import{i as gt$1,t as St$1}from"./chunk-BxgWo7Xl.js";import{a as et,i as bt$1,r as at$1,s as ot}from"./chunk-CCDcyKKb.js";import{D as ii,E as ie,G as se,J as tt,K as sn$1,T as gt$2,U as ri,X as wt$1,_ as be,r as H,v as bt$2,w as ge$1}from"./chunk-a7VOQT-a.js";import{i as R,n as H$1,r as L,t as A$1}from"./chunk-DpU8RvQ4.js";import{c as Yi,n as Fn}from"./chunk-tNwueMjW.js";import{$r as oe,A as EE,An as Yy,Ar as kC,Br as lr,C as C_,Cr as jT,Fn as Zs,Fr as ks,G as Ip,Gi as xE,Gn as ab,Gr as nM,Hr as lv,In as Zy,Mn as Z_,Mt as R$1,Ni as ve,Nr as k_,O as D$1,Ot as Py,Q as K_,Qi as zT,Qr as o_,Rr as l_,S as Bn,Si as sc,Sn as Xb,Sr as jB,Ti as t_,Tr as jf,Un as a_,V as HT,Vi as we,Vn as _v,Vr as lt,Xi as yv,Xn as bo,Xr as nu,Yn as bh,Yr as nt$1,Zn as bs,Zr as oM,_r as hd,b as BT,br as ie$1,bt as Oo,cn as Vh,dn as Vy,dr as fh,gi as r_,ii as pd,in as VC,ir as dh,jt as Qy,kn as Yt$1,l as $w,li as qM,mr as ge$2,nr as cv,o as $T,q as J,qi as yd,sn as Vf,ur as fd,vi as re,wi as sv,wt as PT,xi as s_,xr as iv,xt as PB,y as BI,yi as rv}from"./chunk-zYS0nD1M.js";import{n as s,o as w$1,t as r}from"./chunk-Bhnl8H4w.js";var pe;var V;var nn;var an;var de;var Z;var D;var rn;var T;var on;var wt;var It=w$1(()=>{Xt();qM();qM();sc();ii();gt$2();Vh();H$1();et();ot();ri();R();De();pe=new R$1(`MAT_MENU_PANEL`),V=(()=>{class a{_isAnchor;_elementRef=D$1(Oo);_document=D$1(lr);_focusMonitor=D$1(tt);_parentMenu=D$1(pe,{optional:!0});_changeDetectorRef=D$1(PB);role=`menuitem`;disabled=!1;disabledInteractive=!1;disableRipple=!1;_hovered=new re;_focused=new re;_highlighted=!1;_triggersSubmenu=!1;constructor(){D$1(L).load(at$1),this._parentMenu?.addItem?.(this),this._isAnchor=this._elementRef.nativeElement.tagName===`A`}focus(e,t){this._focusMonitor&&e?this._focusMonitor.focusVia(this._getHostElement(),e,t):this._getHostElement().focus(t),this._focused.next(this)}ngAfterViewInit(){this._focusMonitor&&this._focusMonitor.monitor(this._elementRef,!1)}ngOnDestroy(){this._focusMonitor&&this._focusMonitor.stopMonitoring(this._elementRef),this._parentMenu&&this._parentMenu.removeItem&&this._parentMenu.removeItem(this),this._hovered.complete(),this._focused.complete()}_getTabIndex(){return this.disabled&&!this.disabledInteractive?`-1`:`0`}_getAriaDisabled(){return this._isAnchor?this.disabled||null:this.disabled&&this.disabledInteractive?!0:null}_getDisabled(){return this.disabledInteractive||!this.disabled?null:!0}_getHostElement(){return this._elementRef.nativeElement}_checkDisabled(e){this.disabled&&(e.preventDefault(),e.stopPropagation())}_handleMouseEnter(){this._hovered.next(this)}getLabel(){let e=this._elementRef.nativeElement.cloneNode(!0),t=e.querySelectorAll(`mat-icon, .material-icons, .material-symbols-outlined, .material-symbols-rounded, .material-symbols-sharp`);for(let n=0;n<t.length;n++)t[n].remove();return e.textContent?.trim()||``}_setHighlighted(e){this._highlighted=e,this._changeDetectorRef.markForCheck()}_setTriggersSubmenu(e){this._triggersSubmenu=e,this._changeDetectorRef.markForCheck()}_hasFocus(){return this._document&&this._document.activeElement===this._getHostElement()}static ɵfac=function(t){return new(t||a)};static ɵcmp=(function(){let e=[[[`mat-icon`],[``,`matMenuItemIcon`,``]],`*`],t=[`mat-icon, [matMenuItemIcon]`,`*`];function n(r,i){r&1&&(bh(),ks(0,`svg`,2),Yy(1,`polygon`,3),fd())}return kC({type:a,selectors:[[``,`mat-menu-item`,``]],hostAttrs:[1,`mat-mdc-menu-item`,`mat-focus-indicator`],hostVars:12,hostBindings:function(i,o){i&1&&iv(`click`,function(h){return o._checkDisabled(h)})(`mouseenter`,function(){return o._handleMouseEnter()}),i&2&&(Qy(`role`,o.role)(`tabindex`,o._getTabIndex())(`aria-disabled`,o._getAriaDisabled())(`disabled`,o._getDisabled()),yv(`mat-mdc-menu-item-highlighted`,o._highlighted)(`mat-mdc-menu-item-submenu-trigger`,o._triggersSubmenu)(`mat-mdc-menu-item-disabled`,o.disabled)(`mat-mdc-menu-item-disabled-interactive`,o.disabledInteractive))},inputs:{role:`role`,disabled:[2,`disabled`,`disabled`,jB],disabledInteractive:[2,`disabledInteractive`,`disabledInteractive`,jB],disableRipple:[2,`disableRipple`,`disableRipple`,jB]},exportAs:[`matMenuItem`],ngContentSelectors:t,decls:5,vars:3,consts:[[1,`mat-mdc-menu-item-text`],[`matRipple`,``,1,`mat-mdc-menu-ripple`,3,`matRippleDisabled`,`matRippleTrigger`],[`viewBox`,`0 0 5 10`,`focusable`,`false`,`aria-hidden`,`true`,1,`mat-mdc-menu-submenu-icon`],[`points`,`0,0 5,5 0,10`]],template:function(i,o){i&1&&(r_(e),o_(0),ks(1,`span`,0),o_(2,1),fd(),Yy(3,`div`,1),PT(4,n,2,0,`svg`,2)),i&2&&(ab(3),Zy(`matRippleDisabled`,o.disableRipple||o.disabled)(`matRippleTrigger`,o._getHostElement()),ab(),jT(o._triggersSubmenu?4:-1))},dependencies:[bt$1],encapsulation:2})})()}return a})(),nn=new R$1(`MatMenuContent`),an=new R$1(`mat-menu-default-options`,{providedIn:`root`,factory:()=>({overlapTrigger:!1,xPosition:`after`,yPosition:`below`,backdropClass:`cdk-overlay-transparent-backdrop`})}),de=`_mat-menu-enter`,Z=`_mat-menu-exit`,D=(()=>{class a{_elementRef=D$1(Oo);_changeDetectorRef=D$1(PB);_injector=D$1(oe);_keyManager;_xPosition;_yPosition;_firstItemFocusRef;_exitFallbackTimeout;_animationsDisabled=sn$1();_allItems;_directDescendantItems=new bs;_classList={};_panelAnimationState=`void`;_animationDone=new re;_isAnimating=nt$1(!1);parentMenu;direction;overlayPanelClass;backdropClass;ariaLabel;ariaLabelledby;ariaDescribedby;get xPosition(){return this._xPosition}set xPosition(e){this._xPosition=e,this.setPositionClasses()}get yPosition(){return this._yPosition}set yPosition(e){this._yPosition=e,this.setPositionClasses()}templateRef;items;lazyContent;overlapTrigger=!1;hasBackdrop;get panelClass(){return this._previousPanelClass}set panelClass(e){let t=this._previousPanelClass,n=r({},this._classList);t&&t.length&&t.split(` `).forEach(r=>{n[r]=!1}),this._previousPanelClass=e,e&&e.length&&(e.split(` `).forEach(r=>{n[r]=!0}),this._elementRef.nativeElement.className=``),this._classList=n}_previousPanelClass=``;get classList(){return this.panelClass}set classList(e){this.panelClass=e}closed=new lt;close=this.closed;panelId=D$1(ge$1).getId(`mat-menu-panel-`);constructor(){let e=D$1(an);this.overlayPanelClass=e.overlayPanelClass||``,this._xPosition=e.xPosition,this._yPosition=e.yPosition,this.backdropClass=e.backdropClass,this.overlapTrigger=e.overlapTrigger,this.hasBackdrop=e.hasBackdrop}ngOnInit(){this.setPositionClasses()}ngAfterContentInit(){this._updateDirectDescendants(),this._keyManager=new be(this._directDescendantItems).withWrap().withTypeAhead().withHomeAndEnd().skipPredicate(e=>e.disabled&&!e.disabledInteractive),this._keyManager.tabOut.subscribe(()=>this.closed.emit(`tab`)),this._directDescendantItems.changes.pipe(jf(this._directDescendantItems),Vf(e=>xE(...e.map(t=>t._focused)))).subscribe(e=>this._keyManager.updateActiveItem(e)),this._directDescendantItems.changes.subscribe(e=>{let t=this._keyManager;if(this._panelAnimationState===`enter`&&t.activeItem?._hasFocus()){let n=e.toArray(),r=Math.max(0,Math.min(n.length-1,t.activeItemIndex||0));n[r]&&!n[r].disabled?t.setActiveItem(r):t.setNextItemActive()}})}ngOnDestroy(){this._keyManager?.destroy(),this._directDescendantItems.destroy(),this.closed.complete(),this._firstItemFocusRef?.destroy(),clearTimeout(this._exitFallbackTimeout)}_hovered(){return this._directDescendantItems.changes.pipe(jf(this._directDescendantItems),Vf(t=>xE(...t.map(n=>n._hovered))))}addItem(e){}removeItem(e){}_handleKeydown(e){let t=e.keyCode,n=this._keyManager;switch(t){case 27:bt$2(e)||(e.preventDefault(),this.closed.emit(`keydown`));break;case 37:this.parentMenu&&this.direction===`ltr`&&this.closed.emit(`keydown`);break;case 39:this.parentMenu&&this.direction===`rtl`&&this.closed.emit(`keydown`);break;default:(t===38||t===40)&&n.setFocusOrigin(`keyboard`),n.onKeydown(e);return}}focusFirstItem(e=`program`){this._firstItemFocusRef?.destroy(),this._firstItemFocusRef=$w(()=>{let t=this._resolvePanel();if(!t||!t.contains(document.activeElement)){let n=this._keyManager;n.setFocusOrigin(e).setFirstItemActive(),!n.activeItem&&t&&t.focus()}},{injector:this._injector})}resetActiveItem(){this._keyManager.setActiveItem(-1)}setElevation(e){}setPositionClasses(e=this.xPosition,t=this.yPosition){this._classList=s(r({},this._classList),{"mat-menu-before":e===`before`,"mat-menu-after":e===`after`,"mat-menu-above":t===`above`,"mat-menu-below":t===`below`}),this._changeDetectorRef.markForCheck()}_onAnimationDone(e){let t=e===Z;(t||e===de)&&(t&&(clearTimeout(this._exitFallbackTimeout),this._exitFallbackTimeout=void 0),this._animationDone.next(t?`void`:`enter`),this._isAnimating.set(!1))}_onAnimationStart(e){(e===de||e===Z)&&this._isAnimating.set(!0)}_setIsOpen(e){if(this._panelAnimationState=e?`enter`:`void`,e){if(this._keyManager.activeItemIndex===0){let t=this._resolvePanel();t&&(t.scrollTop=0)}}else this._animationsDisabled||(this._exitFallbackTimeout=setTimeout(()=>this._onAnimationDone(Z),200));this._animationsDisabled&&setTimeout(()=>{this._onAnimationDone(e?de:Z)}),this._changeDetectorRef.markForCheck()}_updateDirectDescendants(){this._allItems.changes.pipe(jf(this._allItems)).subscribe(e=>{this._directDescendantItems.reset(e.filter(t=>t._parentMenu===this)),this._directDescendantItems.notifyOnChanges()})}_resolvePanel(){let e=null;return this._directDescendantItems.length&&(e=this._directDescendantItems.first._getHostElement().closest(`[role="menu"]`)),e}static ɵfac=function(t){return new(t||a)};static ɵcmp=(function(){let e=[`*`];function t(n,r){if(n&1){let i=zT();pd(0,`div`,0),sv(`click`,function(){dh(i);let d=t_();return fh(d.closed.emit(`click`))})(`animationstart`,function(d){dh(i);let h=t_();return fh(h._onAnimationStart(d.animationName))})(`animationend`,function(d){dh(i);let h=t_();return fh(h._onAnimationDone(d.animationName))})(`animationcancel`,function(d){dh(i);let h=t_();return fh(h._onAnimationDone(d.animationName))}),pd(1,`div`,1),o_(2),hd()()}if(n&2){let i=t_();C_(i._classList),yv(`mat-menu-panel-animations-disabled`,i._animationsDisabled)(`mat-menu-panel-exit-animation`,i._panelAnimationState===`void`)(`mat-menu-panel-animating`,i._isAnimating()),rv(`id`,i.panelId),Qy(`aria-label`,i.ariaLabel||null)(`aria-labelledby`,i.ariaLabelledby||null)(`aria-describedby`,i.ariaDescribedby||null)}}return kC({type:a,selectors:[[`mat-menu`]],contentQueries:function(r,i,o){if(r&1&&cv(o,nn,5)(o,V,5)(o,V,4),r&2){let d;s_(d=a_())&&(i.lazyContent=d.first),s_(d=a_())&&(i._allItems=d),s_(d=a_())&&(i.items=d)}},viewQuery:function(r,i){if(r&1&&lv(bo,5),r&2){let o;s_(o=a_())&&(i.templateRef=o.first)}},hostVars:3,hostBindings:function(r,i){r&2&&Qy(`aria-label`,null)(`aria-labelledby`,null)(`aria-describedby`,null)},inputs:{backdropClass:`backdropClass`,ariaLabel:[0,`aria-label`,`ariaLabel`],ariaLabelledby:[0,`aria-labelledby`,`ariaLabelledby`],ariaDescribedby:[0,`aria-describedby`,`ariaDescribedby`],xPosition:`xPosition`,yPosition:`yPosition`,overlapTrigger:[2,`overlapTrigger`,`overlapTrigger`,jB],hasBackdrop:[2,`hasBackdrop`,`hasBackdrop`,n=>n==null?null:jB(n)],panelClass:[0,`class`,`panelClass`],classList:`classList`},outputs:{closed:`closed`,close:`close`},exportAs:[`matMenu`],features:[Z_([{provide:pe,useExisting:a}])],ngContentSelectors:e,decls:1,vars:0,consts:[[`tabindex`,`-1`,`role`,`menu`,1,`mat-mdc-menu-panel`,3,`click`,`animationstart`,`animationend`,`animationcancel`,`id`],[1,`mat-mdc-menu-content`]],template:function(r,i){r&1&&(r_(),Vy(0,t,3,12,`ng-template`))},styles:[`mat-menu {
  display: none;
}

.mat-mdc-menu-content {
  margin: 0;
  padding: 8px 0;
  outline: 0;
}
.mat-mdc-menu-content,
.mat-mdc-menu-content .mat-mdc-menu-item .mat-mdc-menu-item-text {
  -moz-osx-font-smoothing: grayscale;
  -webkit-font-smoothing: antialiased;
  flex: 1;
  white-space: normal;
  font-family: var(--%NS%mat-menu-item-label-text-font, var(--%NS%mat-sys-label-large-font));
  line-height: var(--%NS%mat-menu-item-label-text-line-height, var(--%NS%mat-sys-label-large-line-height));
  font-size: var(--%NS%mat-menu-item-label-text-size, var(--%NS%mat-sys-label-large-size));
  letter-spacing: var(--%NS%mat-menu-item-label-text-tracking, var(--%NS%mat-sys-label-large-tracking));
  font-weight: var(--%NS%mat-menu-item-label-text-weight, var(--%NS%mat-sys-label-large-weight));
}

@keyframes _mat-menu-enter {
  from {
    opacity: 0;
    transform: scale(0.8);
  }
  to {
    opacity: 1;
    transform: none;
  }
}
@keyframes _mat-menu-exit {
  from {
    opacity: 1;
  }
  to {
    opacity: 0;
  }
}
.mat-mdc-menu-panel {
  min-width: 112px;
  max-width: 280px;
  overflow: auto;
  box-sizing: border-box;
  outline: 0;
  animation: _mat-menu-enter 120ms cubic-bezier(0, 0, 0.2, 1);
  border-radius: var(--%NS%mat-menu-container-shape, var(--%NS%mat-sys-corner-extra-small));
  background-color: var(--%NS%mat-menu-container-color, var(--%NS%mat-sys-surface-container));
  box-shadow: var(--%NS%mat-menu-container-elevation-shadow, 0px 3px 1px -2px rgba(0, 0, 0, 0.2), 0px 2px 2px 0px rgba(0, 0, 0, 0.14), 0px 1px 5px 0px rgba(0, 0, 0, 0.12));
  will-change: transform, opacity;
}
.mat-mdc-menu-panel.mat-menu-panel-exit-animation {
  animation: _mat-menu-exit 100ms 25ms linear forwards;
}
.mat-mdc-menu-panel.mat-menu-panel-animations-disabled {
  animation: none;
}
.mat-mdc-menu-panel.mat-menu-panel-animating {
  pointer-events: none;
}
.mat-mdc-menu-panel.mat-menu-panel-animating:has(.mat-mdc-menu-content:empty) {
  display: none;
}
@media (forced-colors: active) {
  .mat-mdc-menu-panel {
    outline: solid 1px;
  }
}
.mat-mdc-menu-panel .mat-divider {
  border-top-color: var(--%NS%mat-menu-divider-color, var(--%NS%mat-sys-surface-variant));
  margin-bottom: var(--%NS%mat-menu-divider-bottom-spacing, 8px);
  margin-top: var(--%NS%mat-menu-divider-top-spacing, 8px);
}

.mat-mdc-menu-item {
  display: flex;
  position: relative;
  align-items: center;
  justify-content: flex-start;
  overflow: hidden;
  padding: 0;
  cursor: pointer;
  width: 100%;
  text-align: left;
  box-sizing: border-box;
  color: inherit;
  font-size: inherit;
  background: none;
  text-decoration: none;
  margin: 0;
  min-height: 48px;
  padding-left: var(--%NS%mat-menu-item-leading-spacing, 12px);
  padding-right: var(--%NS%mat-menu-item-trailing-spacing, 12px);
  -webkit-user-select: none;
  user-select: none;
  cursor: pointer;
  outline: none;
  border: none;
  -webkit-tap-highlight-color: transparent;
}
.mat-mdc-menu-item::-moz-focus-inner {
  border: 0;
}
[dir=rtl] .mat-mdc-menu-item {
  padding-left: var(--%NS%mat-menu-item-trailing-spacing, 12px);
  padding-right: var(--%NS%mat-menu-item-leading-spacing, 12px);
}
.mat-mdc-menu-item:has(.material-icons, .material-symbols-outlined, .material-symbols-rounded, .material-symbols-sharp, mat-icon, [matButtonIcon]) {
  padding-left: var(--%NS%mat-menu-item-with-icon-leading-spacing, 12px);
  padding-right: var(--%NS%mat-menu-item-with-icon-trailing-spacing, 12px);
}
[dir=rtl] .mat-mdc-menu-item:has(.material-icons, .material-symbols-outlined, .material-symbols-rounded, .material-symbols-sharp, mat-icon, [matButtonIcon]) {
  padding-left: var(--%NS%mat-menu-item-with-icon-trailing-spacing, 12px);
  padding-right: var(--%NS%mat-menu-item-with-icon-leading-spacing, 12px);
}
.mat-mdc-menu-item, .mat-mdc-menu-item:visited, .mat-mdc-menu-item:link {
  color: var(--%NS%mat-menu-item-label-text-color, var(--%NS%mat-sys-on-surface));
}
.mat-mdc-menu-item .mat-icon-no-color,
.mat-mdc-menu-item .mat-mdc-menu-submenu-icon {
  color: var(--%NS%mat-menu-item-icon-color, var(--%NS%mat-sys-on-surface-variant));
}
.mat-mdc-menu-item[disabled], .mat-mdc-menu-item.mat-mdc-menu-item-disabled {
  cursor: default;
  opacity: 0.38;
}
.mat-mdc-menu-item[disabled]::after, .mat-mdc-menu-item.mat-mdc-menu-item-disabled::after {
  display: block;
  position: absolute;
  content: "";
  top: 0;
  left: 0;
  bottom: 0;
  right: 0;
}
.mat-mdc-menu-item:focus {
  outline: 0;
}
.mat-mdc-menu-item .mat-icon {
  flex-shrink: 0;
  margin-right: var(--%NS%mat-menu-item-spacing, 12px);
  height: var(--%NS%mat-menu-item-icon-size, 24px);
  width: var(--%NS%mat-menu-item-icon-size, 24px);
}
[dir=rtl] .mat-mdc-menu-item {
  text-align: right;
}
[dir=rtl] .mat-mdc-menu-item .mat-icon {
  margin-right: 0;
  margin-left: var(--%NS%mat-menu-item-spacing, 12px);
}
.mat-mdc-menu-item:not([disabled]):hover {
  background-color: var(--%NS%mat-menu-item-hover-state-layer-color, color-mix(in srgb, var(--%NS%mat-sys-on-surface) calc(var(--%NS%mat-sys-hover-state-layer-opacity) * 100%), transparent));
}
.mat-mdc-menu-item:not([disabled]).cdk-program-focused, .mat-mdc-menu-item:not([disabled]).cdk-keyboard-focused, .mat-mdc-menu-item:not([disabled]).mat-mdc-menu-item-highlighted {
  background-color: var(--%NS%mat-menu-item-focus-state-layer-color, color-mix(in srgb, var(--%NS%mat-sys-on-surface) calc(var(--%NS%mat-sys-focus-state-layer-opacity) * 100%), transparent));
}
@media (forced-colors: active) {
  .mat-mdc-menu-item {
    margin-top: 1px;
  }
}

.mat-mdc-menu-submenu-icon {
  width: var(--%NS%mat-menu-item-icon-size, 24px);
  height: 10px;
  fill: currentColor;
  padding-left: var(--%NS%mat-menu-item-spacing, 12px);
}
[dir=rtl] .mat-mdc-menu-submenu-icon {
  padding-right: var(--%NS%mat-menu-item-spacing, 12px);
  padding-left: 0;
}
[dir=rtl] .mat-mdc-menu-submenu-icon polygon {
  transform: scaleX(-1);
  transform-origin: center;
}
@media (forced-colors: active) {
  .mat-mdc-menu-submenu-icon {
    fill: CanvasText;
  }
}

.mat-mdc-menu-item .mat-mdc-menu-ripple {
  top: 0;
  left: 0;
  right: 0;
  bottom: 0;
  position: absolute;
  pointer-events: none;
}
`],encapsulation:2})})()}return a})(),rn=new R$1(`mat-menu-scroll-strategy`,{providedIn:`root`,factory:()=>{let a=D$1(oe);return()=>_t(a)}}),T=/* @__PURE__ */ new WeakMap,on=(()=>{class a{_canHaveBackdrop;_element=D$1(Oo);_viewContainerRef=D$1(Zs);_menuItemInstance=D$1(V,{optional:!0,self:!0});_dir=D$1(A$1,{optional:!0});_focusMonitor=D$1(tt);_ngZone=D$1(we);_injector=D$1(oe);_scrollStrategy=D$1(rn);_changeDetectorRef=D$1(PB);_animationsDisabled=sn$1();_portal;_overlayRef=null;_menuOpen=!1;_closingActionsSubscription=J.EMPTY;_menuCloseSubscription=J.EMPTY;_pendingRemoval;_parentMaterialMenu;_parentInnerPadding;_openedBy=void 0;get _menu(){return this._menuInternal}set _menu(e){e!==this._menuInternal&&(this._menuInternal=e,this._menuCloseSubscription.unsubscribe(),e?(this._parentMaterialMenu,this._menuCloseSubscription=e.close.subscribe(t=>{this._destroyMenu(t),(t===`click`||t===`tab`)&&this._parentMaterialMenu&&this._parentMaterialMenu.closed.emit(t)})):this._destroyMenu(),this._menuItemInstance?._setTriggersSubmenu(this._triggersSubmenu()))}_menuInternal=null;constructor(e){this._canHaveBackdrop=e;let t=D$1(pe,{optional:!0});this._parentMaterialMenu=t instanceof D?t:void 0}ngOnDestroy(){this._menu&&this._ownsMenu(this._menu)&&T.delete(this._menu),this._pendingRemoval?.unsubscribe(),this._menuCloseSubscription.unsubscribe(),this._closingActionsSubscription.unsubscribe(),this._overlayRef&&(this._overlayRef.dispose(),this._overlayRef=null)}get menuOpen(){return this._menuOpen}get dir(){return this._dir&&this._dir.value===`rtl`?`rtl`:`ltr`}_triggersSubmenu(){return!!(this._menuItemInstance&&this._parentMaterialMenu&&this._menu)}_closeMenu(){this._menu?.close.emit()}_openMenu(e){if(this._triggerIsAriaDisabled())return;let t=this._menu;if(this._menuOpen||!t)return;this._pendingRemoval?.unsubscribe();let n=T.get(t);T.set(t,this),n&&n!==this&&n._closeMenu();let r=this._createOverlay(t),i=r.getConfig(),o=i.positionStrategy;this._setPosition(t,o),this._canHaveBackdrop?i.hasBackdrop=t.hasBackdrop==null?!this._triggersSubmenu():t.hasBackdrop:i.hasBackdrop=t.hasBackdrop??!1,r.hasAttached()||(r.attach(this._getPortal(t)),t.lazyContent?.attach(this.menuData)),this._closingActionsSubscription=this._menuClosingActions().subscribe(()=>this._closeMenu()),t.parentMenu=this._triggersSubmenu()?this._parentMaterialMenu:void 0,t.direction=this.dir,e&&t.focusFirstItem(this._openedBy||`program`),this._setIsMenuOpen(!0),t instanceof D&&(t._setIsOpen(!0),t._directDescendantItems.changes.pipe(Ip(t.close)).subscribe(()=>{o.withLockedPosition(!1).reapplyLastPosition(),o.withLockedPosition(!0)}))}focus(e,t){this._focusMonitor&&e?this._focusMonitor.focusVia(this._element,e,t):this._element.nativeElement.focus(t)}_destroyMenu(e){let t=this._overlayRef,n=this._menu;!t||!this.menuOpen||(this._closingActionsSubscription.unsubscribe(),this._pendingRemoval?.unsubscribe(),n instanceof D&&this._ownsMenu(n)?(this._pendingRemoval=n._animationDone.pipe(Yt$1(1)).subscribe(()=>{t.detach(),T.has(n)||n.lazyContent?.detach()}),n._setIsOpen(!1)):(t.detach(),n?.lazyContent?.detach()),n&&this._ownsMenu(n)&&T.delete(n),this.restoreFocus&&(e===`keydown`||!this._openedBy||!this._triggersSubmenu())&&this.focus(this._openedBy),this._openedBy=void 0,this._setIsMenuOpen(!1))}_setIsMenuOpen(e){e!==this._menuOpen&&(this._menuOpen=e,this._menuOpen?this.menuOpened.emit():this.menuClosed.emit(),this._triggersSubmenu()&&this._menuItemInstance._setHighlighted(e),this._changeDetectorRef.markForCheck())}_createOverlay(e){if(!this._overlayRef){let t=this._getOverlayConfig(e);this._subscribeToPositions(e,t.positionStrategy),this._overlayRef=bt(this._injector,t),this._overlayRef.keydownEvents().subscribe(n=>{this._menu instanceof D&&this._menu._handleKeydown(n)})}return this._overlayRef}_getOverlayConfig(e){return new B({positionStrategy:vt(this._injector,this._getOverlayOrigin()).withLockedPosition().withGrowAfterOpen().withTransformOriginOn(`.mat-menu-panel, .mat-mdc-menu-panel`),backdropClass:e.backdropClass||`cdk-overlay-transparent-backdrop`,panelClass:e.overlayPanelClass,scrollStrategy:this._scrollStrategy(),direction:this._dir||`ltr`,disableAnimations:this._animationsDisabled})}_subscribeToPositions(e,t){e.setPositionClasses&&t.positionChanges.subscribe(n=>{this._ngZone.run(()=>{let r=n.connectionPair.overlayX===`start`?`after`:`before`,i=n.connectionPair.overlayY===`top`?`below`:`above`;e.setPositionClasses(r,i)})})}_setPosition(e,t){let[n,r]=e.xPosition===`before`?[`end`,`start`]:[`start`,`end`],[i,o]=e.yPosition===`above`?[`bottom`,`top`]:[`top`,`bottom`],[d,h]=[i,o],[J,ee]=[n,r],R=0;if(this._triggersSubmenu()){if(ee=n=e.xPosition===`before`?`start`:`end`,r=J=n===`end`?`start`:`end`,this._parentMaterialMenu){if(this._parentInnerPadding==null){let _e=this._parentMaterialMenu.items.first;this._parentInnerPadding=_e?_e._getHostElement().offsetTop:0}R=i===`bottom`?this._parentInnerPadding:-this._parentInnerPadding}}else e.overlapTrigger||(d=i===`top`?`bottom`:`top`,h=o===`top`?`bottom`:`top`);t.withPositions([{originX:n,originY:d,overlayX:J,overlayY:i,offsetY:R},{originX:r,originY:d,overlayX:ee,overlayY:i,offsetY:R},{originX:n,originY:h,overlayX:J,overlayY:o,offsetY:-R},{originX:r,originY:h,overlayX:ee,overlayY:o,offsetY:-R}])}_menuClosingActions(){let e=this._getOutsideClickStream(this._overlayRef),t=this._overlayRef.detachments(),n=this._parentMaterialMenu?this._parentMaterialMenu.closed:EE(),r=this._parentMaterialMenu?this._parentMaterialMenu._hovered().pipe(Bn(i=>this._menuOpen&&i!==this._menuItemInstance)):EE();return xE(e,n,r,t)}_getPortal(e){return(!this._portal||this._portal.templateRef!==e.templateRef)&&(this._portal=new M(e.templateRef,this._viewContainerRef)),this._portal}_ownsMenu(e){return T.get(e)===this}_triggerIsAriaDisabled(){return jB(this._element.nativeElement.getAttribute(`aria-disabled`))}static ɵfac=function(t){Xb()};static ɵdir=VC({type:a})}return a})(),wt=(()=>{class a extends on{_cleanupTouchstart;_hoverSubscription=J.EMPTY;get _deprecatedMatMenuTriggerFor(){return this.menu}set _deprecatedMatMenuTriggerFor(e){this.menu=e}get menu(){return this._menu}set menu(e){this._menu=e}menuData;restoreFocus=!0;menuOpened=new lt;onMenuOpen=this.menuOpened;menuClosed=new lt;onMenuClose=this.menuClosed;constructor(){super(!0);let e=D$1(nu);this._cleanupTouchstart=e.listen(this._element.nativeElement,`touchstart`,t=>{se(t)||(this._openedBy=`touch`)},{passive:!0})}triggersSubmenu(){return super._triggersSubmenu()}toggleMenu(){return this.menuOpen?this.closeMenu():this.openMenu()}openMenu(){this._openMenu(!0)}closeMenu(){this._closeMenu()}updatePosition(){this._overlayRef?.updatePosition()}ngAfterContentInit(){this._handleHover()}ngOnDestroy(){super.ngOnDestroy(),this._cleanupTouchstart(),this._hoverSubscription.unsubscribe()}_getOverlayOrigin(){return this._element}_getOutsideClickStream(e){return e.backdropClick()}_handleMousedown(e){ie(e)||(this._openedBy=e.button===0?`mouse`:void 0,this.triggersSubmenu()&&e.preventDefault())}_handleKeydown(e){let t=e.keyCode;(t===13||t===32)&&(this._openedBy=`keyboard`),this.triggersSubmenu()&&(t===39&&this.dir===`ltr`||t===37&&this.dir===`rtl`)&&(this._openedBy=`keyboard`,this.openMenu())}_handleClick(e){this.triggersSubmenu()?(e.stopPropagation(),this.openMenu()):this.toggleMenu()}_handleHover(){this.triggersSubmenu()&&this._parentMaterialMenu&&(this._hoverSubscription=this._parentMaterialMenu._hovered().subscribe(e=>{e===this._menuItemInstance&&!e.disabled&&this._parentMaterialMenu?._panelAnimationState!==`void`&&(this._openedBy=`mouse`,this._openMenu(!1))}))}static ɵfac=function(t){return new(t||a)};static ɵdir=VC({type:a,selectors:[[``,`mat-menu-trigger-for`,``],[``,`matMenuTriggerFor`,``]],hostAttrs:[1,`mat-mdc-menu-trigger`],hostVars:3,hostBindings:function(t,n){t&1&&iv(`click`,function(i){return n._handleClick(i)})(`mousedown`,function(i){return n._handleMousedown(i)})(`keydown`,function(i){return n._handleKeydown(i)}),t&2&&Qy(`aria-haspopup`,n.menu?`menu`:null)(`aria-expanded`,n.menuOpen)(`aria-controls`,n.menuOpen?n.menu?.panelId:null)},inputs:{_deprecatedMatMenuTriggerFor:[0,`mat-menu-trigger-for`,`_deprecatedMatMenuTriggerFor`],menu:[0,`matMenuTriggerFor`,`menu`],menuData:[0,`matMenuTriggerData`,`menuData`],restoreFocus:[0,`matMenuTriggerRestoreFocus`,`restoreFocus`]},outputs:{menuOpened:`menuOpened`,onMenuOpen:`onMenuOpen`,menuClosed:`menuClosed`,onMenuClose:`onMenuClose`},exportAs:[`matMenuTrigger`],features:[Py]})}return a})()});var A;var ge=w$1(()=>{wt$1();Fn();qM();qM();A=class a{destroyRef=D$1(ge$2);isBrowser=Yi(D$1(BI));mediaMatcher=D$1(H);matchers=/* @__PURE__ */ new Map;match(u){let e=this.matchers.get(u);if(e)return e.matches.asReadonly();let t=this.mediaMatcher.matchMedia(u),n=nt$1(t.matches),r=i=>{n.set(i.matches)};return this.isBrowser&&(t.addEventListener(`change`,r),this.destroyRef.onDestroy(()=>{t.removeEventListener(`change`,r)})),this.matchers.set(u,{matches:n,handler:r}),n.asReadonly()}static ɵfac=function(e){return new(e||a)};static ɵprov=ie$1({token:a,factory:a.ɵfac,providedIn:`root`})}});var St=w$1(()=>{ge()});var Tt=w$1(()=>{ge();St()});function un(a,u){if(a&1){let e=zT();ks(0,`a`,20,0),iv(`click`,function(){dh(e);let n=t_(2);return fh(n.selectConversation())}),ks(2,`span`,21),k_(3),fd()()}if(a&2){let e=u.$implicit,t=l_(1);Zy(`routerLink`,K_(3,sn,e.id)),Qy(`data-active`,t.isActive||null),ab(3),yd(` `,e.title,` `)}}function dn(a,u){if(a&1&&(ks(0,`div`,17),k_(1),fd(),ks(2,`div`,18),BT(3,un,4,5,`a`,19,ln),fd()),a&2){let e=u.$implicit;ab(),yd(` `,e.label,` `),ab(2),$T(e.conversations)}}function pn(a,u){if(a&1&&(ks(0,`button`,32)(1,`div`,49),Yy(2,`mat-icon`,50),ks(3,`span`,51),k_(4),fd()(),ks(5,`div`,52),k_(6),fd()()),a&2){let e=u.$implicit;ab(2),Zy(`svgIcon`,e.icon),ab(2),yd(` `,e.title,` `),ab(2),yd(` `,e.description,` `)}}function gn(a,u){if(a&1&&(ks(0,`button`,45),k_(1),fd()),a&2){let e=u.$implicit;ab(),_v(e)}}function hn(a,u){if(a&1){let e=zT();ks(0,`div`,22)(1,`button`,23),iv(`click`,function(){dh(e);let n=t_();return fh(n.panelOpened.set(!0))}),Yy(2,`mat-icon`,24),fd()(),ks(3,`div`,25)(4,`div`,26)(5,`div`,27),Yy(6,`mat-icon`,28),ks(7,`div`,29),k_(8),nM(9,`transloco`),fd(),ks(10,`div`,30),k_(11),nM(12,`transloco`),fd()(),ks(13,`div`,31),BT(14,pn,7,3,`button`,32,cn),fd()()(),ks(16,`div`,33)(17,`div`,34)(18,`div`,35),Yy(19,`textarea`,36),nM(20,`transloco`),ks(21,`div`,37)(22,`button`,8),Yy(23,`mat-icon`,38),fd(),ks(24,`button`,8),Yy(25,`mat-icon`,39),fd(),Yy(26,`div`,40),ks(27,`button`,41)(28,`span`,42),k_(29),Yy(30,`mat-icon`,43),fd()(),ks(31,`mat-menu`,44,1),BT(33,gn,2,1,`button`,45,HT),fd(),ks(35,`button`,46),Yy(36,`mat-icon`,47),fd()()(),ks(37,`div`,48),k_(38),nM(39,`transloco`),fd()()()}if(a&2){let e=l_(32),t=t_();ab(),Zy(`matTooltip`,`Conversations`),ab(7),yd(` `,oM(9,11,`ui.how_can_i_help_you_today`),` `),ab(3),yd(` `,oM(12,13,`ui.pick_a_suggestion_below_or_start_typing`),` `),ab(3),$T(t.suggestions),ab(5),Zy(`placeholder`,oM(20,15,`ui.message_ai_chat`))(`cdkAutosizeMinRows`,1),ab(3),Zy(`matTooltip`,`Attach a file`),ab(2),Zy(`matTooltip`,`Dictate`),ab(3),Zy(`matMenuTriggerFor`,e),ab(2),yd(` `,t.model,` `),ab(4),$T(t.models),ab(2),Zy(`matTooltip`,`Send`),ab(3),yd(` `,oM(39,17,`ui.ai_can_make_mistakes_check_important_info`),` `)}}var sn;var mn;var ln;var cn;var he;var _n=w$1(()=>{at();ae();qM();St$1();gt();Ee();It();ze();b();Ba();w();Tt();qM();sn=a=>[`./`,a],mn=(a,u)=>u.label,ln=(a,u)=>u.id,cn=(a,u)=>u.title;he=class a{aiChatService=D$1(h);media=D$1(A);data=this.aiChatService.data;isMobile=ve(()=>this.media.match(`(max-width: 1023px)`)());model=`Nova 4.5`;models=[`Nova 4.5`,`Nova 4.5 Mini`,`Nova 3 Turbo`];suggestions=[{icon:`code`,title:`Review a migration plan`,description:`Walk through the risky steps before we ship it.`},{icon:`file-text`,title:`Summarize a long document`,description:`Pull out the decisions and the open questions.`},{icon:`lightbulb`,title:`Brainstorm launch angles`,description:`Three positioning options for a new plan.`},{icon:`bug`,title:`Debug a failing query`,description:`Explain a plan and suggest a better index.`}];groups=ve(()=>this.groupConversations());hasConversation=nt$1(!1);panelOpened=nt$1(!1);selectConversation(){this.isMobile()&&this.panelOpened.set(!1)}groupConversations(){let u=[...this.data.conversations].sort((i,o)=>new Date(o.createdAt).getTime()-new Date(i.createdAt).getTime()),e=i=>{let o=new Date(i);return new Date(o.getFullYear(),o.getMonth(),o.getDate()).getTime()},t=e(u[0].createdAt),n=i=>Math.round((t-e(i))/864e5),r=[{label:`Today`,conversations:[]},{label:`Yesterday`,conversations:[]},{label:`Previous 7 days`,conversations:[]}];for(let i of u){let o=n(i.createdAt);r[o===0?0:o===1?1:2].conversations.push(i)}return r.filter(i=>i.conversations.length>0)}static ɵfac=function(e){return new(e||a)};static ɵcmp=kC({type:a,selectors:[[`ai-chat`]],hostAttrs:[1,`lg:h-full`],decls:21,vars:12,consts:[[`rla`,`routerLinkActive`],[`modelMenu`,`matMenu`],[1,`@container`,`mx-auto`,`flex`,`h-full`,`w-full`,`flex-auto`,`flex-col`,`overflow-hidden`],[1,`h-full`,`flex-auto`,`[&_.mat-drawer-backdrop]:fixed`,3,`backdropClick`],[`disableClose`,``,1,`w-72`,`border-r`,`border-neutral-200`,`bg-neutral-50`,`dark:border-neutral-800`,`dark:bg-neutral-900`,3,`mode`,`opened`,`position`,`fixedInViewport`],[1,`flex`,`h-full`,`w-full`,`flex-col`],[1,`flex`,`items-center`,`gap-x-2`,`py-4`,`pr-3`,`pl-4`],[1,`flex-auto`,`text-lg`,`font-semibold`,`tracking-tighter`],[`matIconButton`,``,1,`text-neutral-500`,3,`matTooltip`],[`svgIcon`,`square-pen`],[1,`px-4`],[1,`w-full`],[`matPrefix`,``,`svgIcon`,`search`],[`matInput`,``,3,`placeholder`],[1,`mt-4`,`flex-auto`,`overflow-y-auto`,`px-2`,`pb-4`],[1,`flex`,`flex-auto`,`flex-col`,`overflow-hidden`],[3,`activate`,`deactivate`],[1,`px-2`,`pt-4`,`pb-1`,`text-xs`,`font-medium`,`text-neutral-500`,`uppercase`],[1,`flex`,`flex-col`,`gap-y-1`],[`routerLinkActive`,`bg-neutral-700/10 dark:bg-neutral-300/10`,1,`flex`,`items-center`,`rounded-lg`,`px-2`,`py-2`,`not-data-active:hover:bg-neutral-700/5`,`dark:not-data-active:hover:bg-neutral-300/5`,3,`routerLink`],[`routerLinkActive`,`bg-neutral-700/10 dark:bg-neutral-300/10`,1,`flex`,`items-center`,`rounded-lg`,`px-2`,`py-2`,`not-data-active:hover:bg-neutral-700/5`,`dark:not-data-active:hover:bg-neutral-300/5`,3,`click`,`routerLink`],[1,`min-w-0`,`flex-auto`,`truncate`],[1,`flex`,`items-center`,`gap-x-2`,`px-4`,`py-4`,`lg:hidden`],[`matIconButton`,``,1,`text-neutral-500`,3,`click`,`matTooltip`],[`svgIcon`,`menu`],[1,`flex`,`flex-auto`,`flex-col`,`items-center`,`justify-center`,`px-6`,`py-8`,`lg:px-8`],[1,`w-full`,`max-w-3xl`],[1,`flex`,`flex-col`,`items-center`,`text-center`],[`svgIcon`,`sparkles`,1,`size-10`,`text-primary-600`],[1,`mt-4`,`text-2xl`,`font-semibold`,`tracking-tighter`,`sm:text-3xl`],[1,`mt-1`,`text-neutral-500`],[1,`mt-8`,`grid`,`grid-cols-1`,`gap-3`,`@xl:grid-cols-2`],[`type`,`button`,1,`flex`,`cursor-pointer`,`flex-col`,`gap-y-1`,`rounded-xl`,`border`,`p-4`,`text-left`,`hover:bg-neutral-100`,`dark:hover:bg-white/2.5`],[1,`px-6`,`pb-6`,`lg:px-8`],[1,`mx-auto`,`w-full`,`max-w-3xl`],[1,`rounded-2xl`,`border`,`bg-white`,`p-2`,`dark:bg-neutral-800`],[`cdkTextareaAutosize`,``,`cdkAutosizeMaxRows`,`8`,1,`w-full`,`resize-none`,`border-0`,`bg-transparent`,`px-2`,`py-2`,`outline-none`,3,`placeholder`,`cdkAutosizeMinRows`],[1,`flex`,`items-center`,`gap-x-1`],[`svgIcon`,`paperclip`],[`svgIcon`,`mic`],[1,`flex-auto`],[`type`,`button`,1,`text-sm`,`font-medium`,`text-neutral-500`,3,`matMenuTriggerFor`],[1,`flex`,`items-center`,`gap-x-1`,`px-2`,`py-1`],[`svgIcon`,`chevron-down`,1,`size-4`],[`xPosition`,`before`],[`mat-menu-item`,``],[`matIconButton`,``,1,`bg-primary-600`,`text-white`,3,`matTooltip`],[`svgIcon`,`send`],[1,`mt-2`,`text-center`,`text-xs`,`text-neutral-400`],[1,`flex`,`items-center`,`gap-x-2`],[1,`size-4`,`shrink-0`,`text-neutral-400`,3,`svgIcon`],[1,`text-sm`,`font-medium`],[1,`text-sm`,`text-neutral-500`]],template:function(e,t){e&1&&(ks(0,`div`,2)(1,`mat-sidenav-container`,3),iv(`backdropClick`,function(){return t.panelOpened.set(!1)}),ks(2,`mat-sidenav`,4)(3,`div`,5)(4,`div`,6)(5,`div`,7),k_(6),nM(7,`transloco`),fd(),ks(8,`button`,8),Yy(9,`mat-icon`,9),fd()(),ks(10,`div`,10)(11,`mat-form-field`,11),Yy(12,`mat-icon`,12)(13,`input`,13),nM(14,`transloco`),fd()(),ks(15,`div`,14),BT(16,dn,5,1,null,null,mn),fd()()(),ks(18,`mat-sidenav-content`,15)(19,`router-outlet`,16),iv(`activate`,function(){return t.hasConversation.set(!0)})(`deactivate`,function(){return t.hasConversation.set(!1)}),fd(),PT(20,hn,40,19),fd()()()),e&2&&(ab(2),Zy(`mode`,t.isMobile()?`over`:`side`)(`opened`,!t.isMobile()||t.panelOpened())(`position`,`start`)(`fixedInViewport`,t.isMobile()),ab(4),yd(` `,oM(7,8,`ui.ai_chat`),` `),ab(2),Zy(`matTooltip`,`New chat`),ab(5),Zy(`placeholder`,oM(14,10,`ui.search_chats`)),ab(3),$T(t.groups()),ab(4),jT(t.hasConversation()?-1:20))},dependencies:[Oe,zt,gt$1,rt,yt,Mt,D,V,wt,Ae,nt,ye,Vt,Yt,Ta,Pr,Nt],encapsulation:2})}});export{he as a,_n as i,It as n,wt as o,V as r,D as t};