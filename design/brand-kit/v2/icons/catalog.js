const el=id=>document.getElementById(id),items=[...document.querySelectorAll('.grid button')],norm=s=>s.toLowerCase().normalize('NFD').replace(/[\u0300-\u036f]/g,'').replace(/ß/g,'ss').replace(/[- ]/g,'')
function filter(){
 const terms=el('q').value.trim().split(/\s+/).map(norm),cat=el('cat').value
 let n=0
 for(let b of items){b.hidden=!((!cat||(cat==='old'?b.dataset.old==='true':b.closest('section').dataset.index===cat))&&terms.every(t=>norm(b.dataset.search).includes(t)));if(!b.hidden)n++}
 for(let s of document.querySelectorAll('section'))s.hidden=!s.querySelector('button:not([hidden])')
 el('count').textContent=n?n+' icons':'No matches'
}
el('q').oninput=el('cat').onchange=filter
el('size').onchange=e=>document.body.style.setProperty('--size',e.target.value+'px')
el('theme').onclick=()=>{let on=document.body.classList.toggle('reverse');el('theme').setAttribute('aria-pressed',String(on));el('theme').textContent=on?'Petrol on paper':'Ivory on petrol'}
for(const b of items)b.onclick=()=>{
 const id=b.dataset.id,icon=b.querySelector('svg')
 el('large').replaceChildren(icon.cloneNode(true))
 el('name').textContent=id;el('de').textContent=b.querySelector('span').textContent
 el('origin').textContent=(id.startsWith('kenny-')?'Kenny':'Lucide')+' · 24 px · 1.8 stroke'
 for(let c of ['svg','petrol','ivory'])el(c).href=c==='svg'?'icons/'+id+'.svg':c+'/'+id+'.png'
 el('razor').onclick=()=>{el('code').value='<KennyIcon Name="'+id+'" />';el('msg').textContent=''}
 el('inline').onclick=()=>{el('code').value=icon.outerHTML;el('msg').textContent=''}
 el('razor').click();el('detail').showModal()
}
el('close').onclick=()=>el('detail').close()
el('copy').onclick=async()=>{try{await navigator.clipboard.writeText(el('code').value);el('msg').textContent='Copied'}catch{el('code').select();el('msg').textContent='Code selected. Use your device’s Copy command.'}}
