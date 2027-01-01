'use strict';
// Loaded before the page is drawn, so night colors never flash white.
(()=>{let night=false;try{night=localStorage.getItem('watchdog.colors')==='night';}catch{}document.documentElement.dataset.colors=night?'night':'day';})();
document.addEventListener('DOMContentLoaded',()=>{
 const theme=document.getElementById('themeToggle'),menu=document.getElementById('menuToggle');
 const label=()=>{theme.textContent=document.documentElement.dataset.colors==='night'?'Day colors':'Night colors';};
 theme.onclick=()=>{const next=document.documentElement.dataset.colors==='night'?'day':'night';document.documentElement.dataset.colors=next;try{localStorage.setItem('watchdog.colors',next);}catch{}label();};
 menu.onclick=()=>{const open=document.body.classList.toggle('menu-open');menu.setAttribute('aria-expanded',open);menu.textContent=open?'Close':'Menu';};
 document.addEventListener('keydown',e=>{if(e.key==='Escape'&&document.body.classList.contains('menu-open')){closeMenu();menu.focus();}});
 document.getElementById('navigation').addEventListener('click',e=>{if(e.target.closest('a'))closeMenu();});
 label();closeMenu();
});
function closeMenu(){
 document.body.classList.remove('menu-open');
 const menu=document.getElementById('menuToggle');menu.setAttribute('aria-expanded','false');menu.textContent='Menu';
 const page=location.hash.split('?')[0]||'#dashboard';
 for(const a of document.querySelectorAll('#navigation a'))if(a.getAttribute('href')===page)a.setAttribute('aria-current','page');else a.removeAttribute('aria-current');
}
