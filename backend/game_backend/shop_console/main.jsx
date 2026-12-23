import React, {useState} from 'react'
import {createRoot} from 'react-dom/client'
import './style.css'

import {api,signIn,logout,listOffers,saveOffer,deleteOffer} from './api'
import {Offers,newOffer} from './offers'
import {Prestige} from './prestige'
import {WeaponStats,weaponChanges} from './weaponStats'

const tabs = {config:'Валюта и кейс',offers:'Оружие',weapons:'Характеристики',prestige:'Престиж'}
const path = tab=>'/v1/shop-console/'+tab
const rarities = {COMMON:'Обычное', RARE:'Редкое', EPIC:'Эпическое', LEGENDARY:'Легендарное'}
const weapons = {sword:'Меч', axe:'Топор', spear:'Копьё'}
const pct = n => n.toLocaleString('ru-RU',{maximumFractionDigits:4}) + ' %'
function Brand() {
  return <div className="brand"><svg width="35" height="40" viewBox="0 0 36 40" fill="none" aria-hidden="true">
    <path d="M18 2 33 7V19Q32 29 18 38Q4 29 3 19V7Z" stroke="currentColor" strokeWidth="2.4"/>
    <path d="M18 7 21 12 19 23H17L15 12ZM11 21H25V24H11ZM16 24H20V30H16Z" fill="currentColor"/>
  </svg>Vatican Defendor</div>
}

function Field({label,value,onChange,max=2147483647}) {
  return <label><span>{label}</span>
    <input type="number" step="1" min="1" max={max} required value={value}
      onChange={e=>onChange(e.target.value === '' ? '' : Number(e.target.value))}/>
  </label>
}

function App() {
  const [catalog,setCatalog]=useState([])
  const [saved,save]=useState(null), [draft,set]=useState(null)
  const [busy,lock]=useState(false), [error,fail]=useState(''), [notice,tell]=useState('')
  const [tab,setTab]=useState('config'), [rows,setRows]=useState([]), [file,attach]=useState(null)
  const dirty = !!file || JSON.stringify(saved)!==JSON.stringify(draft)
  const accept=data=>{save(data);set(data);attach(null)}
  const discard=()=>!dirty||confirm('Отменить несохранённые изменения?')
  const change=patch=>{set({...draft,...patch});tell('');fail('')}
  const select=row=>{if(discard()){accept(row);tell('');fail('')}}
  async function open(next) {
    if(next==='offers') {
      const items=await listOffers()
      setRows(items)
      accept(items.find(x=>x.id===saved?.id)||items[0]||newOffer())
    } else accept(await api(path(next)))
    setTab(next)
  }
  React.useEffect(()=>{
    if(!dirty)return
    function warn(e){e.preventDefault();e.returnValue=true}
    window.addEventListener('beforeunload',warn)
    return ()=>window.removeEventListener('beforeunload',warn)
  },[dirty])
  async function run(action) {
    if (busy) return
    lock(true);fail('');tell('')
    try {await action()} catch (e) {
      if(e.status===401 || e.status===403) {
        await logout()
        accept(null)
      }
      const specific={
        'Shop offer ID already exists':'Этот ID уже занят. Задайте другой ID.',
        'Shop catalog limit reached':'В каталоге может быть до 200 товаров.',
        'Prestige bonus conflicts with purchased level':'Следующий бонус должен превышать уже купленный игроками. Проверьте проценты уровней.',
      }
      fail(specific[e.detail]||({401:saved?'Сеанс истёк. Войдите снова.':'Проверьте логин и пароль.',
        403:'Для доступа нужна роль ADMIN.',409:'Версия изменилась. Обновите данные и повторите правки.',
        404:'Товар удалён. Обновите список.',413:'Файл слишком большой.',422:'Проверьте значения полей и формат изображения.',429:'Слишком много попыток. Попробуйте позже.'})[e.status]
        || 'Нет подтверждения от сервера. Обновите данные.')
    } finally {lock(false)}
  }
  function login(e) {
    e.preventDefault()
    const form=new FormData(e.target)
    run(async()=>{
      await signIn(form)
      try {
        await open('config')
        setCatalog(await api('/v1/weapon-configurations'))
      } catch(e) { await logout(); accept(null); throw e }
    })
  }
  if (!draft) return <div className="login">
    <form onSubmit={login}>
      <Brand/><h1>Магазин и престиж</h1>
      <p>Войдите с игровым аккаунтом администратора.</p>
      <label>Логин<input name="login" autoComplete="username" required autoFocus/></label>
      <label>Пароль<input name="password" type="password" autoComplete="current-password" required/></label>
      {error && <p role="alert">{error}</p>}
      <button disabled={busy}>{busy?'Проверяем…':'Войти'}</button>
    </form>
  </div>

  function remove() {
    if(!confirm('Удалить «'+saved.title+'» из магазина? Повторно использовать ID будет нельзя.'))return
    run(async()=>{
      await deleteOffer(saved)
      const remaining=rows.filter(x=>x.id!==saved.id)
      setRows(remaining);accept(remaining[0]||newOffer());tell('Товар удалён')
    })
  }
  function publish(e) {
    e.preventDefault()
    const prompt=tab==='weapons'
      ?'Опубликовать для всех игроков изменения оружия ('+Object.keys(weaponChanges(saved,draft).changes).join(', ')+')?'
      :'Применить изменения для всех игроков на Sacura?'
    if (!dirty || !confirm(prompt))return
    run(async()=>{
      if(tab==='offers'){
        const row=await saveOffer(draft,file)
        setRows(draft.revision?rows.map(x=>x.id===row.id?row:x):[row,...rows])
        accept(row);tell('Товар сохранён')
      } else {
        const body=tab==='weapons'?weaponChanges(saved,draft):draft
        const next=await api(path(tab),'PUT',body)
        accept(next);tell('Версия '+next.version+' опубликована')
      }
    })
  }
  return <>
    <header><div className="wrap"><Brand/><span>Sacura</span>
      <button className="quiet" disabled={busy} onClick={()=>discard()&&run(async()=>{await logout();accept(null)})}>Выйти</button>
    </div></header>
    <nav className="wrap" aria-label="Настройки игры">{Object.entries(tabs).map(([key,title])=>
      <button key={key} type="button" aria-current={tab===key?'page':undefined} disabled={busy}
        onClick={()=>key!==tab&&discard()&&run(()=>open(key))}>{title}</button>)}</nav>
    <form className="wrap editor" onSubmit={publish}>
      <div className="title"><h1>{({config:'Магазин валюты',offers:'Магазин оружия',weapons:'Характеристики оружия',prestige:'Улучшения престижа'})[tab]}</h1>
        {tab!=='offers'&&<span>{saved.version?'Версия '+saved.version:'Базовая версия'}</span>}</div>
      <fieldset disabled={busy}>
        {tab==='config'?<Currency {...{draft,change,catalog}}/>:tab==='offers'?
          <Offers {...{draft,change,rows,select,catalog,file,attach,remove}}/>:tab==='weapons'?
          <WeaponStats {...{draft,saved,change}}/>:<Prestige {...{draft,change}}/>}
      </fieldset>
      <footer>
        <span role={error?'alert':'status'}>{error||notice||(dirty?'Есть изменения':'Все изменения сохранены')}</span>
        <button type="button" className="quiet" disabled={busy} onClick={()=>discard()&&run(()=>open(tab))}>Обновить</button>
        <button disabled={busy||!dirty}>{busy?'Подождите…':tab==='offers'?'Сохранить товар':'Опубликовать'}</button>
      </footer>
    </form>
  </>
}
function Currency({draft,change,catalog}) {
  const box=draft.weaponCase, drops=box.drops
  const updateCase=patch=>change({weaponCase:{...box,...patch}})
  const sum=drops.reduce((n,x)=>n+Number(x.weight),0)
  const groups=[...new Set(drops.map(d=>d.rarity))]
  const unused=catalog.filter(w=>!drops.some(d=>d.weapon===w.Id))
  function addWeapon(id) {
    const w=unused.find(x=>x.Id===id)
    if (w) updateCase({drops:[...drops,{weapon:id,rarity:Object.keys(rarities)[w.Rarity],weight:1}]})
  }
  function removeWeapon(d) {
    const keep=drops.filter(row=>row!==d)
    if(!keep.length) return
    const guarantee=keep.some(x=>x.rarity===box.guaranteedRarity)?box.guaranteedRarity:keep[0].rarity
    updateCase({drops:keep,guaranteedRarity:guarantee})
  }
  const chance=weight=>sum?pct(100*weight/sum):'—'
  return <>
        <div className="settings">
          <section><h2>Валюта и энергия</h2>
            <Field label="Кристаллов за тестовое пополнение" value={draft.testGems} onChange={testGems=>change({testGems})}/>
            {['prestige','energy'].map(key=><div className="pair" key={key}>
              <Field label={key==='energy'?'Энергия':'Престиж'} value={draft[key].quantity}
                onChange={quantity=>change({[key]:{...draft[key],quantity}})}/>
              <Field label="Цена в кристаллах" value={draft[key].price}
                onChange={price=>change({[key]:{...draft[key],price}})}/>
            </div>)}
          </section>
          <section><h2>Кейс с оружием</h2>
            <Field label="Цена в кристаллах" value={box.price} onChange={price=>updateCase({price})}/>
            <div className="pair"><label>Гарантия<select value={box.guaranteedRarity}
              onChange={e=>updateCase({guaranteedRarity:e.target.value})}>
              {groups.map(key=><option key={key} value={key}>{rarities[key]||key}</option>)}
            </select></label>
            <Field label="Порог гарантии" max={1000000} value={box.pityThreshold} onChange={pityThreshold=>updateCase({pityThreshold})}/></div>
            <p>Счётчик обнуляется при выпадении оружия выбранной редкости.</p>
          </section>
        </div>
        <section className="loot"><div className="lootTitle"><h2>Шансы выпадения</h2>
          {unused.length>0&&<select aria-label="Добавить оружие" value="" onChange={e=>addWeapon(e.target.value)}>
            <option value="">+ Добавить оружие</option>
            {unused.map(w=><option key={w.Id} value={w.Id}>{w.Name} · {Object.values(rarities)[w.Rarity]}</option>)}
          </select>}</div>
          <p>Шанс равен доле веса предмета в общей сумме весов. Гарантия учитывается отдельно.</p>
          <div className="settings">{groups.map(group=><div key={group}>
            <h3>{rarities[group]||group}<strong>{chance(drops.filter(d=>d.rarity===group).reduce((n,d)=>n+Number(d.weight),0))}</strong></h3>
            {drops.map((d,i)=>d.rarity===group&&<div className="item" key={d.weapon}>
              <img src={'/v1/weapons/media/'+d.weapon+'.png'} alt=""/>
              <span>{weapons[d.weapon.split('.')[0]]||d.weapon}</span>
              <Field label="Вес" max={1000000} value={d.weight} onChange={weight=>updateCase({drops:drops.map((row,j)=>j===i?{...row,weight}:row)})}/>
              <output>{chance(d.weight)}</output>
              <button type="button" className="quiet remove" aria-label={'Убрать '+d.weapon} title="Убрать из кейса" disabled={drops.length===1} onClick={()=>removeWeapon(d)}>×</button>
            </div>)}
          </div>)}</div>
        </section>
  </>
}

createRoot(document.getElementById('root')).render(<App/>)
