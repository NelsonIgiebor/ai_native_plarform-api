import{$K as fM,A as zt,BG as KC,DJ as w,EK as YB,EU as M,FG as Id,Fq as pN,GG as LM,HK as cv,IK as ab,Iq as pv,JH as Yt,JK as eM,KW as un,LK as bv,NW as Fn,PG as IM,Pq as ov,RW as dn,Rq as qM,SJ as zy,Tq as nM,UK as dM,Wq as rv,XK as e_,YG as Mh,YH as gt$1,ZG as Nh,_G as Cv,_J as yv,d as en,eK as Os,f as je,fJ as yM,g as tn,iJ as vM,iq as gh,k as gt,nq as gN,oq as hh,qH as St,rq as gd,sJ as ve,tK as Ov,uK as R,uq as iv,vG as D,vJ as yw,vq as ko,wU as A,xB as io,xG as EN}from"./main-KGQ6NTJ4.js";var fe;var de;var be;var me;var le=w(()=>{e_();e_();Fn();A();fe=new R(`mat-progress-spinner-default-options`,{providedIn:`root`,factory:()=>({diameter:de})}),de=100,be=10,me=(()=>{class v{_elementRef=D(ko);_noopAnimations;get color(){return this._color||this._defaultColor}set color(e){this._color=e}_color;_defaultColor=`primary`;_determinateCircle;constructor(){let e=D(fe),c=M(),s=this._elementRef.nativeElement;this._noopAnimations=c===`di-disabled`&&!!e&&!e._forceAnimations,this.mode=s.nodeName.toLowerCase()===`mat-spinner`?`indeterminate`:`determinate`,!this._noopAnimations&&c===`reduced-motion`&&s.classList.add(`mat-progress-spinner-reduced-motion`),e&&(e.color&&(this.color=this._defaultColor=e.color),e.diameter&&(this.diameter=e.diameter),e.strokeWidth&&(this.strokeWidth=e.strokeWidth))}mode;get value(){return this.mode===`determinate`?this._value:0}set value(e){this._value=Math.max(0,Math.min(100,e||0))}_value=0;get diameter(){return this._diameter}set diameter(e){this._diameter=e||0}_diameter=de;get strokeWidth(){return this._strokeWidth??this.diameter/10}set strokeWidth(e){this._strokeWidth=e||0}_strokeWidth;_circleRadius(){return(this.diameter-be)/2}_viewBox(){let e=this._circleRadius()*2+this.strokeWidth;return`0 0 ${e} ${e}`}_strokeCircumference(){return 2*Math.PI*this._circleRadius()}_strokeDashOffset(){return this.mode===`determinate`?this._strokeCircumference()*(100-this._value)/100:null}_circleStrokeWidth(){return this.strokeWidth/this.diameter*100}static ɵfac=function(c){return new(c||v)};static ɵcmp=(function(){let e=[`determinateSpinner`];function c(s,d){if(s&1&&(Mh(),Os(0,`svg`,11),iv(1,`circle`,12),gd()),s&2){let r=fM();rv(`viewBox`,r._viewBox()),yw(),Cv(`stroke-dasharray`,r._strokeCircumference(),`px`)(`stroke-dashoffset`,r._strokeCircumference()/2,`px`)(`stroke-width`,r._circleStrokeWidth(),`%`),rv(`r`,r._circleRadius())}}return KC({type:v,selectors:[[`mat-progress-spinner`],[`mat-spinner`]],viewQuery:function(d,r){if(d&1&&yv(e,5),d&2){let g;yM(g=vM())&&(r._determinateCircle=g.first)}},hostAttrs:[`role`,`progressbar`,`tabindex`,`-1`,1,`mat-mdc-progress-spinner`,`mdc-circular-progress`],hostVars:18,hostBindings:function(d,r){d&2&&(rv(`aria-valuemin`,0)(`aria-valuemax`,100)(`aria-valuenow`,r.mode===`determinate`?r.value:null)(`mode`,r.mode),LM(`mat-`+r.color),Cv(`width`,r.diameter,`px`)(`height`,r.diameter,`px`)(`--%NS%mat-progress-spinner-size`,r.diameter+`px`)(`--%NS%mat-progress-spinner-active-indicator-width`,r.diameter+`px`),bv(`_mat-animation-noopable`,r._noopAnimations)(`mdc-circular-progress--indeterminate`,r.mode===`indeterminate`))},inputs:{color:`color`,mode:`mode`,value:[2,`value`,`value`,YB],diameter:[2,`diameter`,`diameter`,YB],strokeWidth:[2,`strokeWidth`,`strokeWidth`,YB]},exportAs:[`matProgressSpinner`],decls:14,vars:11,consts:[[`circle`,``],[`determinateSpinner`,``],[`aria-hidden`,`true`,1,`mdc-circular-progress__determinate-container`],[`xmlns`,`http://www.w3.org/2000/svg`,`focusable`,`false`,1,`mdc-circular-progress__determinate-circle-graphic`],[`cx`,`50%`,`cy`,`50%`,1,`mdc-circular-progress__determinate-circle`],[`aria-hidden`,`true`,1,`mdc-circular-progress__indeterminate-container`],[1,`mdc-circular-progress__spinner-layer`],[1,`mdc-circular-progress__circle-clipper`,`mdc-circular-progress__circle-left`],[3,`ngTemplateOutlet`],[1,`mdc-circular-progress__gap-patch`],[1,`mdc-circular-progress__circle-clipper`,`mdc-circular-progress__circle-right`],[`xmlns`,`http://www.w3.org/2000/svg`,`focusable`,`false`,1,`mdc-circular-progress__indeterminate-circle-graphic`],[`cx`,`50%`,`cy`,`50%`]],template:function(d,r){if(d&1&&(zy(0,c,2,8,`ng-template`,null,0,EN),Os(2,`div`,2,1),Mh(),Os(4,`svg`,3),iv(5,`circle`,4),gd()(),Nh(),Os(6,`div`,5)(7,`div`,6)(8,`div`,7),cv(9,8),gd(),Os(10,`div`,9),cv(11,8),gd(),Os(12,`div`,10),cv(13,8),gd()()()),d&2){let g=IM(1);yw(4),rv(`viewBox`,r._viewBox()),yw(),Cv(`stroke-dasharray`,r._strokeCircumference(),`px`)(`stroke-dashoffset`,r._strokeDashOffset(),`px`)(`stroke-width`,r._circleStrokeWidth(),`%`),rv(`r`,r._circleRadius()),yw(4),ov(`ngTemplateOutlet`,g),yw(2),ov(`ngTemplateOutlet`,g),yw(2),ov(`ngTemplateOutlet`,g)}},dependencies:[un],styles:[`.mat-mdc-progress-spinner {
  --%NS%mat-progress-spinner-animation-multiplier: 1;
  display: block;
  overflow: hidden;
  line-height: 0;
  position: relative;
  direction: ltr;
  transition: opacity 250ms cubic-bezier(0.4, 0, 0.6, 1);
}
.mat-mdc-progress-spinner circle {
  stroke-width: var(--%NS%mat-progress-spinner-active-indicator-width, 4px);
}
.mat-mdc-progress-spinner._mat-animation-noopable, .mat-mdc-progress-spinner._mat-animation-noopable .mdc-circular-progress__determinate-circle {
  transition: none !important;
}
.mat-mdc-progress-spinner._mat-animation-noopable .mdc-circular-progress__indeterminate-circle-graphic,
.mat-mdc-progress-spinner._mat-animation-noopable .mdc-circular-progress__spinner-layer,
.mat-mdc-progress-spinner._mat-animation-noopable .mdc-circular-progress__indeterminate-container {
  animation: none !important;
}
.mat-mdc-progress-spinner._mat-animation-noopable .mdc-circular-progress__indeterminate-container circle {
  stroke-dasharray: 0 !important;
}
@media (forced-colors: active) {
  .mat-mdc-progress-spinner .mdc-circular-progress__indeterminate-circle-graphic,
  .mat-mdc-progress-spinner .mdc-circular-progress__determinate-circle {
    stroke: currentColor;
    stroke: CanvasText;
  }
}

.mat-progress-spinner-reduced-motion {
  --%NS%mat-progress-spinner-animation-multiplier: 1.25;
}

.mdc-circular-progress__determinate-container,
.mdc-circular-progress__indeterminate-circle-graphic,
.mdc-circular-progress__indeterminate-container,
.mdc-circular-progress__spinner-layer {
  position: absolute;
  width: 100%;
  height: 100%;
}

.mdc-circular-progress__determinate-container {
  transform: rotate(-90deg);
}
.mdc-circular-progress--indeterminate .mdc-circular-progress__determinate-container {
  opacity: 0;
}

.mdc-circular-progress__indeterminate-container {
  font-size: 0;
  letter-spacing: 0;
  white-space: nowrap;
  opacity: 0;
}
.mdc-circular-progress--indeterminate .mdc-circular-progress__indeterminate-container {
  opacity: 1;
  animation: mdc-circular-progress-container-rotate calc(1568.2352941176ms * var(--%NS%mat-progress-spinner-animation-multiplier)) linear infinite;
}

.mdc-circular-progress__determinate-circle-graphic,
.mdc-circular-progress__indeterminate-circle-graphic {
  fill: transparent;
}

.mat-mdc-progress-spinner .mdc-circular-progress__determinate-circle,
.mat-mdc-progress-spinner .mdc-circular-progress__indeterminate-circle-graphic {
  stroke: var(--%NS%mat-progress-spinner-active-indicator-color, var(--%NS%mat-sys-primary));
}
@media (forced-colors: active) {
  .mat-mdc-progress-spinner .mdc-circular-progress__determinate-circle,
  .mat-mdc-progress-spinner .mdc-circular-progress__indeterminate-circle-graphic {
    stroke: CanvasText;
  }
}

.mdc-circular-progress__determinate-circle {
  transition: stroke-dashoffset 500ms cubic-bezier(0, 0, 0.2, 1);
}

.mdc-circular-progress__gap-patch {
  position: absolute;
  top: 0;
  left: 47.5%;
  box-sizing: border-box;
  width: 5%;
  height: 100%;
  overflow: hidden;
}

.mdc-circular-progress__gap-patch .mdc-circular-progress__indeterminate-circle-graphic {
  left: -900%;
  width: 2000%;
  transform: rotate(180deg);
}
.mdc-circular-progress__circle-clipper .mdc-circular-progress__indeterminate-circle-graphic {
  width: 200%;
}
.mdc-circular-progress__circle-right .mdc-circular-progress__indeterminate-circle-graphic {
  left: -100%;
}
.mdc-circular-progress--indeterminate .mdc-circular-progress__circle-left .mdc-circular-progress__indeterminate-circle-graphic {
  animation: mdc-circular-progress-left-spin calc(1333ms * var(--%NS%mat-progress-spinner-animation-multiplier)) cubic-bezier(0.4, 0, 0.2, 1) infinite both;
}
.mdc-circular-progress--indeterminate .mdc-circular-progress__circle-right .mdc-circular-progress__indeterminate-circle-graphic {
  animation: mdc-circular-progress-right-spin calc(1333ms * var(--%NS%mat-progress-spinner-animation-multiplier)) cubic-bezier(0.4, 0, 0.2, 1) infinite both;
}

.mdc-circular-progress__circle-clipper {
  display: inline-flex;
  position: relative;
  width: 50%;
  height: 100%;
  overflow: hidden;
}

.mdc-circular-progress--indeterminate .mdc-circular-progress__spinner-layer {
  animation: mdc-circular-progress-spinner-layer-rotate calc(5332ms * var(--%NS%mat-progress-spinner-animation-multiplier)) cubic-bezier(0.4, 0, 0.2, 1) infinite both;
}

@keyframes mdc-circular-progress-container-rotate {
  to {
    transform: rotate(360deg);
  }
}
@keyframes mdc-circular-progress-spinner-layer-rotate {
  12.5% {
    transform: rotate(135deg);
  }
  25% {
    transform: rotate(270deg);
  }
  37.5% {
    transform: rotate(405deg);
  }
  50% {
    transform: rotate(540deg);
  }
  62.5% {
    transform: rotate(675deg);
  }
  75% {
    transform: rotate(810deg);
  }
  87.5% {
    transform: rotate(945deg);
  }
  100% {
    transform: rotate(1080deg);
  }
}
@keyframes mdc-circular-progress-left-spin {
  from {
    transform: rotate(265deg);
  }
  50% {
    transform: rotate(130deg);
  }
  to {
    transform: rotate(265deg);
  }
}
@keyframes mdc-circular-progress-right-spin {
  from {
    transform: rotate(-265deg);
  }
  50% {
    transform: rotate(-130deg);
  }
  to {
    transform: rotate(-265deg);
  }
}
`],encapsulation:2})})()}return v})()});var Fe;w(()=>{Fn();e_();e_();St();gt();le();je();je();Fe=class z{action=tn();addon=this.action.addon;label=ve(()=>this.addon().label);ariaLabel=ve(()=>this.addon().ariaLabel);isIconOnly=ve(()=>{let e=this.addon();return!!e.icon&&!e.label});static ɵfac=function(c){return new(c||z)};static ɵcmp=(function(){function e(t,l){t&1&&(iv(0,`mat-progress-spinner`,4),Os(1,`span`,5),qM(2,`Loading…`),gd())}function c(t,l){if(t&1&&(Os(0,`mat-icon`,3),qM(1),gd()),t&2){let n=fM(2);yw(),Ov(n.addon().icon)}}function s(t,l){if(t&1){let n=dM();Os(0,`button`,2),pN(1,`dynamicText`),pN(2,`async`),pv(`click`,function(){hh(n);let T=fM();return gh(T.action.dispatch())}),eM(3,e,3,0)(4,c,2,1,`mat-icon`,3),gd()}if(t&2){let n=fM();ov(`color`,n.addon().color??null)(`disabled`,n.action.disabled()||n.action.loading()),rv(`aria-label`,gN(2,7,gN(1,5,n.ariaLabel()))??null)(`aria-busy`,n.action.loading()||null),yw(3),nM(n.action.loading()?3:4)}}function d(t,l){t&1&&(iv(0,`mat-progress-spinner`,4),Os(1,`span`,5),qM(2,`Loading…`),gd())}function r(t,l){t&1&&(Os(0,`mat-icon`,3),qM(1),gd()),t&2&&(yw(),Ov(l))}function g(t,l){if(t&1){let n=dM();Os(0,`button`,6),pN(1,`dynamicText`),pN(2,`async`),pv(`click`,function(){hh(n);let T=fM();return gh(T.action.dispatch())}),eM(3,d,3,0)(4,r,2,1,`mat-icon`,3),qM(5),pN(6,`dynamicText`),pN(7,`async`),gd()}if(t&2){let n,m=fM();ov(`color`,m.addon().color??null)(`disabled`,m.action.disabled()||m.action.loading()),rv(`aria-label`,gN(2,8,gN(1,6,m.ariaLabel()))??null)(`aria-busy`,m.action.loading()||null),yw(3),nM(m.action.loading()?3:(n=m.addon().icon)?4:-1,n),yw(2),Id(` `,gN(7,12,gN(6,10,m.label())),` `)}}return KC({type:z,selectors:[[`df-mat-button-addon`]],features:[ab([en])],decls:2,vars:1,consts:[[`mat-icon-button`,``,`type`,`button`,3,`color`,`disabled`],[`mat-button`,``,`type`,`button`,3,`color`,`disabled`],[`mat-icon-button`,``,`type`,`button`,3,`click`,`color`,`disabled`],[`aria-hidden`,`true`],[`mode`,`indeterminate`,`diameter`,`18`,`aria-hidden`,`true`],[`role`,`status`,1,`df-mat-sr-only`],[`mat-button`,``,`type`,`button`,3,`click`,`color`,`disabled`]],template:function(l,n){l&1&&eM(0,s,5,9,`button`,0)(1,g,8,14,`button`,1),l&2&&nM(n.isIconOnly()?0:1)},dependencies:[Yt,gt$1,zt,me,io,dn],styles:[`.df-mat-sr-only[_ngcontent-%COMP%]{position:absolute;width:1px;height:1px;padding:0;margin:-1px;overflow:hidden;clip:rect(0,0,0,0);white-space:nowrap;border:0}`]})})()}})();export{Fe as MatButtonAddonComponent};