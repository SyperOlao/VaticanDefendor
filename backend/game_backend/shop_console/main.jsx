import React, {useState} from 'react'
import {createRoot} from 'react-dom/client'
import './style.css'
import {Icon} from './icons'
import {Experiments,TestActions,newTest,playersForTests} from './experiments'
import {ServerDashboard} from './serverDashboard'
import logo from './logo.svg'

import {api,signIn,restore,logout,listOffers,saveOffer,deleteOffer} from './api'
import {Offers,newOffer} from './offers'
import {Prestige} from './prestige'
import {WeaponStats,weaponChanges} from './weaponStats'

const tabs = {config:'Валюта и кейс',offers:'Оружие',weapons:'Характеристики',prestige:'Престиж',experiments:'A/B-тесты'}
const path = tab=>'/v1/shop-console/'+tab
const rarities = {COMMON:'Обычное', RARE:'Редкое', EPIC:'Эпическое', LEGENDARY:'Легендарное'}
const titles = {config:'Магазин валюты',offers:'Магазин оружия',weapons:'Характеристики оружия',prestige:'Улучшения престижа',experiments:'A/B-тесты старта'}
const pct = n => n.toLocaleString('ru-RU',{maximumFractionDigits:4}) + ' %'

// The console serves only HTML, JS and CSS. Share the bundled SVG with the tab icon.
const logoUrl=URL.createObjectURL(new Blob([logo],{type:'image/svg+xml'}))
const favicon=document.createElement('link')
favicon.rel='icon'
favicon.href=logoUrl
document.head.append(favicon)

const themeKey='vatican.shopConsole.theme'
try {
  if(localStorage.getItem(themeKey)==='light')document.documentElement.dataset.theme='light'
} catch { /* Storage is optional. */ }

function ThemeToggle() {
  const [light,setLight]=useState(document.documentElement.dataset.theme==='light')
  const label=light?'Включить тёмную тему':'Включить светлую тему'
  function toggle() {
    const theme=light?'dark':'light'
    document.documentElement.dataset.theme=theme
    setLight(!light)
    try { localStorage.setItem(themeKey,theme) } catch { /* Keep the choice for this page. */ }
  }
  return <button type="button" className="quiet theme" title={label} aria-label={label} onClick={toggle}>
    <Icon name={light?'moon':'sun'}/>
  </button>
}

function Brand() {
  return <div className="brand">
    <img src={logoUrl} alt=""/>
    Vatican Defendor
  </div>
}

function Field({label,value,onChange,max=2147483647,icon,context}) {
  return <label><span>{label}</span>
    <span className="number">
      {icon&&<Icon name={icon}/>}
      <input type="number" step="1" min="1" max={max} required value={value}
        aria-label={context?label+' — '+context:undefined}
        onChange={e=>onChange(e.target.value === '' ? '' : Number(e.target.value))}/>
    </span>
  </label>
}

function App() {
  const [checking,check]=useState(true)
  const [players,setPlayers]=useState([])
  const [catalog,setCatalog]=useState([])
  const [monitoring,showMonitor]=useState(false)
  const [saved,save]=useState(null), [draft,set]=useState(null)
  const [busy,lock]=useState(false), [error,fail]=useState(''), [notice,tell]=useState('')
  const [tab,setTab]=useState('config'), [rows,setRows]=useState([]), [file,attach]=useState(null)
  const dirty = !!file || JSON.stringify(saved)!==JSON.stringify(draft)
  const accept=data=>{save(data);set(data);attach(null)}
  const discard=()=>!dirty||confirm('Отменить несохранённые изменения?')
  const change=patch=>{set({...draft,...patch});tell('');fail('')}
  const select=row=>{if(discard()){accept(row);tell('');fail('')}}
  async function open(next) {
    if(next==='experiments'){
      const [{tests},directory]=await Promise.all([api(path(next)),playersForTests()])
      setPlayers(directory)
      setRows(tests)
      accept(tests.find(x=>x.id===saved?.id)||tests[0]||newTest())
    } else if(next==='offers') {
      const items=await listOffers()
      setRows(items)
      accept(items.find(x=>x.id===saved?.id)||items[0]||newOffer())
    } else accept(await api(path(next)))
    history.replaceState(null,'',next==='experiments'?'#experiments':location.pathname)
    setTab(next)
    if(next!==tab)window.scrollTo(0,0)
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
        accept(null)
        if(e.status===403) await logout().catch(()=>{})
      }
      const specific={
        'Player already assigned':'Игрок уже участвует в другом тесте. Обновите список.',
        'Empty group':'Назначьте хотя бы одного игрока в каждую группу.',
        'Duplicate group name':'Названия групп должны различаться.',
        'Experiment closed':'Тест уже завершён.',
        'Unknown player':'Профиль не найден. Обновите список игроков.',
        'Unknown starter weapon':'Оружия нет в каталоге. Обновите страницу.',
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
  async function loadConsole() {
    try {
      await open(location.hash==='#experiments'?'experiments':'config')
      setCatalog(await api('/v1/weapon-configurations'))
    } catch(e) {
      accept(null)
      throw e
    }
  }
  React.useEffect(()=>{
    run(async()=>{
      try {
        if(await restore()) await loadConsole()
      } finally {check(false)}
    })
  },[])
  function login(e) {
    e.preventDefault()
    const form=new FormData(e.target)
    run(async()=>{
      await signIn(form)
      await loadConsole()
    })
  }
  if (checking) return <div className="login"><p role="status">Проверяем вход…</p></div>
  if (!draft) return <div className="login">
    <ThemeToggle/>
    <form onSubmit={login}>
      <Brand/><h1>Управление игрой</h1>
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
    if(tab==='experiments'){
      const status=e.nativeEvent.submitter?.value
      if(!status||draft.status==='finished'||(!dirty&&status===draft.status))return
      const {results,...body}=draft
      const action={active:'Применить наборы в новых онлайн-матчах для '+Object.keys(body.members).length+' игроков?',
        paused:'Сохранить тест на паузе? Новые матчи будут запускаться без его наборов.',
        finished:'Завершить тест? Результаты останутся доступны, редактирование закроется.'}
      if(action[status]&&!confirm(action[status]))return
      run(async()=>{
        const {selected,tests}=await api(path(tab),'PUT',{...body,status})
        setRows(tests)
        accept(tests.find(t=>t.id===selected))
        tell({active:'Тест запущен',paused:'Тест на паузе',finished:'Тест завершён',draft:'Черновик сохранён'}[status])
      })
      return
    }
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
    <header><div className="wrap">
      <Brand/>
      <nav aria-label="Настройки игры">{Object.entries(tabs).map(([key,title])=>
        <button key={key} type="button" aria-current={tab===key?'page':undefined} disabled={busy}
          onClick={()=>key!==tab&&discard()&&run(()=>open(key))}>
          <Icon name={key==='config'?'gem':key==='experiments'?'chart':key}/>{title}
        </button>)}</nav>
      <button type="button" className="quiet server" aria-haspopup="dialog" aria-label="Нагрузка сервера Sacura"
        title="Нагрузка сервера Sacura" disabled={busy} onClick={()=>showMonitor(true)}>
        <Icon name="server"/><span>Sacura</span>
      </button>
      <ThemeToggle/>
      <button className="quiet exit" disabled={busy} onClick={()=>discard()&&run(async()=>{accept(null);await logout()})}>
        <Icon name="exit"/>Выйти
      </button>
    </div></header>
    {monitoring&&<ServerDashboard close={()=>showMonitor(false)}/>}
    <form className={tab==='experiments'?'wrap editor abEditor':'wrap editor'} onSubmit={publish}>
      <div className="toolbar">
        <div className="title"><h1>{titles[tab]}</h1>
          {tab!=='offers'&&(tab!=='experiments'||saved.version>0)&&<span>{saved.version?'Версия '+saved.version:'Базовая версия'}</span>}</div>
        <div className="actions">
          <span role={error?'alert':'status'} className={dirty&&!error?'changed':''}>
            <Icon name={error||dirty||busy?'info':'check'}/>
            {error||notice||(busy?'Подождите…':dirty?'Есть изменения':tab==='experiments'&&!draft.id?'Новый тест':'Все изменения сохранены')}
          </span>
          <button type="button" className="secondary" disabled={busy} onClick={()=>discard()&&run(()=>open(tab))}>
            <Icon name="refresh"/>Обновить
          </button>
          {tab==='experiments'?<TestActions {...{busy,dirty,draft}}/>:<button disabled={busy||!dirty}>
            <Icon name="publish"/>{tab==='offers'?'Сохранить товар':'Опубликовать'}
          </button>}
        </div>
      </div>
      <fieldset disabled={busy}>
        {tab==='experiments'?<Experiments key={(draft.id||'new')+'-'+draft.version} {...{draft,change,catalog,rows,select,players,dirty}}/>:tab==='config'?<Currency {...{draft,change,catalog}}/>:tab==='offers'?
          <Offers {...{draft,change,rows,select,catalog,file,attach,remove}}/>:tab==='weapons'?
          <WeaponStats {...{draft,saved,change}}/>:<Prestige {...{draft,change}}/>}
      </fieldset>
    </form>
  </>
}
function Currency({draft,change,catalog}) {
  const box=draft.weaponCase, drops=box.drops
  const updateCase=patch=>change({weaponCase:{...box,...patch}})
  const [guaranteed,showGuarantee]=useState(false)
  const validWeights=drops.every(d=>Number.isInteger(d.weight)&&d.weight>0&&d.weight<=1000000)
  const groups=[...new Set(drops.map(d=>d.rarity))].map(rarity=>{
    const items=drops.filter(d=>d.rarity===rarity)
    const weight=validWeights?items.reduce((n,d)=>n+d.weight,0):0
    return {rarity,items,weight}
  })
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
  const eligible=rarity=>!guaranteed||rarity===box.guaranteedRarity
  const distribution=groups.filter(g=>eligible(g.rarity))
  const total=distribution.reduce((n,g)=>n+g.weight,0)
  const threshold=box.pityThreshold
  const rarityName=rarities[box.guaranteedRarity]?.toLowerCase()||box.guaranteedRarity
  const chance=(rarity,weight)=>total?pct(eligible(rarity)?100*weight/total:0):'—'
  return <>
    <div className="settings">
      <section>
        <h2><Icon name="gem"/>Валюта и энергия</h2>
        <Field label="Кристаллы за тестовое пополнение" icon="gem" value={draft.testGems} onChange={testGems=>change({testGems})}/>
        {['prestige','energy'].map(key=>{
          const name=key==='energy'?'Энергия':'Престиж'
          return <div className="pair" key={key}>
            <Field label={name} icon={key} value={draft[key].quantity}
              onChange={quantity=>change({[key]:{...draft[key],quantity}})}/>
            <Field label="Цена в кристаллах" icon="gem" context={name} value={draft[key].price}
              onChange={price=>change({[key]:{...draft[key],price}})}/>
          </div>
        })}
      </section>
      <section className="case">
        <h2><Icon name="case"/>Кейс с оружием</h2>
        <Field label="Цена в кристаллах" icon="gem" context="Кейс" value={box.price} onChange={price=>updateCase({price})}/>
        <div className="pair">
          <label>Редкость гарантии<select value={box.guaranteedRarity}
            onChange={e=>updateCase({guaranteedRarity:e.target.value})}>
            {groups.map(({rarity})=><option key={rarity} value={rarity}>{rarities[rarity]||rarity}</option>)}
          </select></label>
          <Field label="Порог гарантии" max={1000000} value={box.pityThreshold} onChange={pityThreshold=>updateCase({pityThreshold})}/>
        </div>
        <p className="hint"><Icon name="info"/>
          {Number.isInteger(threshold)&&threshold>0&&threshold<=1000000
            ?`На ${threshold}-м открытии гарантировано ${rarityName} оружие. Если оно выпадет раньше, отсчёт начнётся заново.`
            :'Укажите порог от 1 до 1 000 000 открытий.'}
        </p>
      </section>
    </div>
    <section className="loot">
      <div className="lootTitle">
        <h2><Icon name="chart"/>Шансы выпадения</h2>
        <div className="segments" role="group" aria-label="Расчёт шансов">
          <button type="button" aria-pressed={!guaranteed} onClick={()=>showGuarantee(false)}>Обычное открытие</button>
          <button type="button" aria-pressed={guaranteed} onClick={()=>showGuarantee(true)}>По гарантии</button>
        </div>
        {unused.length>0&&<label className="addWeapon">
          <Icon name="plus"/>Добавить оружие
          <select aria-label="Добавить оружие" value="" onChange={e=>addWeapon(e.target.value)}>
            <option value="" disabled>Добавить оружие</option>
            {unused.map(w=><option key={w.Id} value={w.Id}>{w.Name} — {Object.values(rarities)[w.Rarity]}</option>)}
          </select>
        </label>}
      </div>
      {!validWeights
        ?<p role="alert">Укажите целый вес от 1 до 1 000 000 для каждого предмета.</p>
        :<p>{guaranteed?'При гарантии учитываются только веса оружия выбранной редкости.'
          :'Шанс равен весу предмета, делённому на сумму всех весов.'}</p>}
      <svg className="distribution" viewBox={'0 0 '+(total||1)+' 1'} preserveAspectRatio="none" aria-hidden="true">
        {distribution.map(({rarity,weight},i,shown)=>
          <rect key={rarity} data-rarity={rarity} x={shown.slice(0,i).reduce((n,g)=>n+g.weight,0)} width={weight} height="1"/>)}
      </svg>
      <div className="settings">{groups.map(({rarity,items,weight})=>
        <div className="dropGroup" key={rarity} data-rarity={rarity}>
          <div className="item columns">
            <h3>{rarities[rarity]||rarity} <strong>{chance(rarity,weight)}</strong></h3>
            <span>Вес</span><span>Шанс</span>
          </div>
          <div>{items.map(d=>{
            const weapon=catalog.find(w=>w.Id===d.weapon)
            const name=weapon?.Name||d.weapon
            const context=name+', '+(rarities[rarity]||rarity)
            return <div className="item" key={d.weapon}>
              <img src={'/v1/weapons/media/'+d.weapon+'.png'} alt=""/>
              <span>{name}</span>
              <Field label="Вес" context={context} max={1000000} value={d.weight}
                onChange={weight=>updateCase({drops:drops.map(row=>row===d?{...row,weight}:row)})}/>
              <output>{chance(rarity,d.weight)}</output>
              <button type="button" className="quiet remove" aria-label={'Убрать из кейса — '+context}
                title="Убрать из кейса" disabled={drops.length===1} onClick={()=>removeWeapon(d)}><Icon name="trash"/></button>
            </div>
          })}</div>
        </div>)}</div>
    </section>
  </>
}

createRoot(document.getElementById('root')).render(<App/>)
