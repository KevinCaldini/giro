const C=128; const d2r=a=>a*Math.PI/180; const pt=(r,a)=>[C+r*Math.cos(d2r(a)),C+r*Math.sin(d2r(a))].map(v=>v.toFixed(2)).join(',');
function seg(c,R,r,G){const oo=Math.asin(G/2/R)*57.2958,io=Math.asin(G/2/r)*57.2958;
 return `M${pt(R,c-36+oo)} A${R},${R} 0 0 1 ${pt(R,c+36-oo)} L${pt(r,c+36-io)} A${r},${r} 0 0 0 ${pt(r,c-36+io)} Z`;}
const cs=[162,234,306,18,90];
const doc=(x,y,s,fill,fold)=>`<g transform="translate(${x} ${y}) scale(${s})"><path d="M-14,-20 H6 L16,-10 V18 a4,4 0 0 1 -4,4 H-12 a4,4 0 0 1 -4,-4 V-16 a4,4 0 0 1 4,-4 Z" fill="${fill}"/><path d="M6,-20 V-12 a2,2 0 0 0 2,2 H16 Z" fill="${fold}"/></g>`;
function A(id){ // anel refinado (cinza + 1 azul), centro claro
 let o=`<defs><linearGradient id="${id}g" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#5A5F6B"/><stop offset="1" stop-color="#2E3138"/></linearGradient>
 <linearGradient id="${id}a" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#8FE0FF"/><stop offset="1" stop-color="#1F8BE8"/></linearGradient>
 <linearGradient id="${id}c" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#FFFFFF"/><stop offset="1" stop-color="#DDE3EC"/></linearGradient>
 <linearGradient id="${id}d" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#4CC2FF"/><stop offset="1" stop-color="#1A73D9"/></linearGradient></defs>`;
 cs.forEach(c=>o+=`<path d="${seg(c,116,74,14)}" fill="${c===306?`url(#${id}a)`:`url(#${id}g)`}" stroke="${c===306?`url(#${id}a)`:`url(#${id}g)`}" stroke-width="10" stroke-linejoin="round"/>`);
 o+=`<circle cx="128" cy="128" r="56" fill="url(#${id}c)"/>`+doc(128,128,1.45,`url(#${id}d)`,'#A9DCFF');
 return o;}
function B(id){ // anel com as cores dos formatos
 const cols={162:['#4D8FE8','#1B5BC4'],234:['#B48CFF','#7A4FD6'],306:['#3CC27A','#0F7A43'],18:['#9AA3B2','#5D6676'],90:['#FF6B6B','#C4262E']};
 let o='<defs>';
 for(const c of cs) o+=`<linearGradient id="${id}${c}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="${cols[c][0]}"/><stop offset="1" stop-color="${cols[c][1]}"/></linearGradient>`;
 o+=`<linearGradient id="${id}c" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#3A3D45"/><stop offset="1" stop-color="#1E2026"/></linearGradient></defs>`;
 cs.forEach(c=>o+=`<path d="${seg(c,116,76,14)}" fill="url(#${id}${c})" stroke="url(#${id}${c})" stroke-width="10" stroke-linejoin="round"/>`);
 o+=`<circle cx="128" cy="128" r="58" fill="url(#${id}c)"/>`+doc(128,128,1.45,'#F4F6FA','#C5CCD8');
 return o;}
function Cc(id){ // giro em movimento: duas setas em círculo + documento
 let o=`<defs><linearGradient id="${id}r" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#8FE0FF"/><stop offset="1" stop-color="#1F6FE0"/></linearGradient>
 <linearGradient id="${id}d" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#FFFFFF"/><stop offset="1" stop-color="#DCE2EB"/></linearGradient></defs>`;
 const R=98,w=26;
 const arc=(a0,a1)=>`M${pt(R,a0)} A${R},${R} 0 0 1 ${pt(R,a1)}`;
 o+=`<path d="${arc(200,330)}" fill="none" stroke="url(#${id}r)" stroke-width="${w}" stroke-linecap="round"/>`;
 o+=`<path d="${arc(20,150)}" fill="none" stroke="url(#${id}r)" stroke-width="${w}" stroke-linecap="round"/>`;
 const head=(a)=>{const p=pt(R,a).split(',').map(Number);const t=d2r(a+90);const n=d2r(a);
  const tip=[p[0]+Math.cos(t)*30,p[1]+Math.sin(t)*30],l=[p[0]+Math.cos(n)*28,p[1]+Math.sin(n)*28],r=[p[0]-Math.cos(n)*28,p[1]-Math.sin(n)*28];
  return `<path d="M${l} L${tip} L${r} Z" fill="url(#${id}r)" stroke="url(#${id}r)" stroke-width="6" stroke-linejoin="round"/>`;};
 o+=head(330)+head(150);
 o+=`<circle cx="128" cy="128" r="52" fill="#25272D"/>`+doc(128,128,1.4,`url(#${id}d)`,'#AEB7C5');
 return o;}
const variants=[['A','Anel refinado',A],['B','Anel colorido',B],['C','Giro em movimento',Cc]];
let html=`<!DOCTYPE html><html><head><style>body{margin:0;background:#f3f3f3;font-family:Inter,sans-serif;width:1500px}
.row{display:flex;gap:0}.col{width:500px;padding:34px 0 30px;text-align:center}.dark{background:#1f1f1f}.light{background:#f3f3f3}
h2{font-size:26px;margin:0 0 18px;color:#111}.dark h2{color:#fff}.sm{display:flex;gap:22px;justify-content:center;align-items:flex-end;margin-top:18px}
.lab{font-size:13px;color:#777;margin-top:6px}</style></head><body>`;
const svg=(f,id,s)=>`<svg width="${s}" height="${s}" viewBox="0 0 256 256">${f(id)}</svg>`;
for(const bg of ['dark','light']){
 html+=`<div class="row">`;
 variants.forEach(([k,n,f])=>{html+=`<div class="col ${bg}">${bg==='dark'?`<h2>${k} — ${n}</h2>`:''}${svg(f,k+bg,220)}<div class="sm">${svg(f,k+bg+'48',48)}${svg(f,k+bg+'32',32)}${svg(f,k+bg+'16',16)}</div></div>`});
 html+=`</div>`;}
html+=`</body></html>`;
require('fs').writeFileSync(__dirname+'/logos.html',html);
// arquivos individuais 256
variants.forEach(([k,n,f])=>require('fs').writeFileSync(__dirname+`/logo-${k}.html`,`<!DOCTYPE html><html><body style="margin:0;background:transparent"><svg id="s" width="256" height="256" viewBox="0 0 256 256">${f(k)}</svg></body></html>`));
