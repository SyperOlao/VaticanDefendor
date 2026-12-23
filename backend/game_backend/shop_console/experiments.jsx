import React,{useState} from 'react'
import {api} from './api'
import {Icon} from './icons'
import './experiments.css'

const letter=i=>String.fromCharCode(65+i)
const statusText={draft:'Черновик',active:'Идёт',paused:'На паузе',finished:'Завершён'}
const resources={wood:'Дерево',stone:'Камень',iron:'Железо'}
const rarity=['обычное','редкое','эпическое','легендарное']
const group=(name,wood=150,weapon='sword.common')=>({name,wood,stone:0,iron:0,weapon})
export const newTest=()=>({id:null,version:0,name:'',status:'draft',members:{},results:[],
  groups:[group('Контроль'),group('Вариант B',300,'spear.common')]})

export async function playersForTests(){
  const players=[]
  let after=''
  for(;;){
    const page=await api('/v1/shop-console/experiment-players'+after)
    if(!page.length)break
    const names=await api('/v1/auth/experiment-logins','POST',page.map(p=>p.id))
    for(const player of page)players.push({...player,login:names[player.id]})
    if(page.length<250)break
    after='?after='+page.at(-1).id
  }
  return players.sort((a,b)=>(a.login||a.name).localeCompare(b.login||b.name,'ru'))
}

export function TestActions({busy,dirty,draft}){
  const active=draft.status==='active',finished=draft.status==='finished'
  return !finished&&<>
    {(!active||dirty)&&<button name="state" value={draft.status} className="secondary" disabled={busy||!dirty}>
      {draft.status==='draft'?'Сохранить черновик':'Сохранить версию'}</button>}
    {(!active||!dirty)&&<button disabled={busy||(active&&dirty)} name="state" value={active?'paused':'active'}>
      {active?'Пауза':draft.status==='paused'?'Продолжить':'Запустить тест'}</button>}
  </>
}

export function Experiments({draft,change,catalog,rows,select,players,dirty}){
  const {members,groups,status}=draft
  const [query,search]=useState(''),[scope,filter]=useState('all'),[checked,check]=useState([])
  const closed=status==='finished'
  const other=new Map()
  for(const test of rows)if(test.status==='active'&&test.id!==draft.id)
    for(const id of Object.keys(test.members))other.set(id,test.name)
  const visible=players.filter(p=>
    [p.login,p.name,p.id].some(v=>v?.toLowerCase().includes(query.trim().toLowerCase()))&&
    (scope==='all'||(scope==='free'?members[p.id]==null&&!other.has(p.id):scope==='members'?members[p.id]!=null:String(members[p.id])===scope)))
  const editable=visible.filter(p=>!other.has(p.id)||members[p.id]!=null)
  const marked=editable.filter(p=>checked.includes(p.id)).map(p=>p.id)
  const count=i=>Object.values(members).filter(x=>x===i).length
  const audience=n=>n+' '+({one:'игрок',few:'игрока',many:'игроков'}[new Intl.PluralRules('ru').select(n)]||'игроков')
  const update=(i,patch)=>change({groups:groups.map((g,j)=>j===i?{...g,...patch}:g)})
  function drop(i){
    if(count(i)&&!confirm('Снять назначения с игроков этой группы?'))return
    const next={}
    for(const [id,index] of Object.entries(members))if(index!==i)next[id]=index>i?index-1:index
    change({groups:groups.filter((_,j)=>j!==i),members:next})
    filter('all')
  }
  function assign(ids,value){
    const next={...members}
    for(const id of ids)delete next[id]
    if(value==='balance'){
      const shuffled=[...ids]
      const sizes=groups.map((_,i)=>Object.values(next).filter(x=>x===i).length)
      while(shuffled.length){
        const id=shuffled.splice(Math.floor(Math.random()*shuffled.length),1)[0]
        const i=sizes.indexOf(Math.min(...sizes))
        next[id]=i
        sizes[i]++
      }
    }else if(value!=='')for(const id of ids)next[id]=Number(value)
    change({members:next})
    check([])
  }
  const opts=groups.map((g,i)=><option key={i} value={i}>{letter(i)} — {g.name}</option>)
  const weapon=id=>catalog.find(w=>w.Id===id)
  return <div className="ab">
    <div className="abLine">
      <select aria-label="Выбрать тест" value={draft.id||''} onChange={e=>select(rows.find(t=>t.id===e.target.value)||newTest())}>
        <option value="">Новый тест</option>
        {rows.map(t=><option key={t.id} value={t.id}>{t.name} — {statusText[t.status]}</option>)}
      </select>
      <button type="button" className="secondary" onClick={()=>select(newTest())}><Icon name="plus"/>Новый тест</button>
      {draft.id&&<button type="button" className="secondary" onClick={()=>select({...newTest(),name:(draft.name+' (копия)').slice(0,80),groups})}>Копировать наборы</button>}
      {status==='paused'&&<button className="quiet danger" name="state" value="finished" disabled={dirty}>Завершить тест</button>}
    </div>
    <div className="abLine abName">
      <label>Название теста<input disabled={closed} value={draft.name} required maxLength={80}
        placeholder="Например, первый бой с копьём" onChange={e=>change({name:e.target.value})}/></label>
      <span className={'abStatus '+status}>{statusText[status]}</span>
      <span>{audience(Object.keys(members).length)}</span>
    </div>
    <div className="abLine"><h2>Стартовые наборы</h2>
      {!closed&&<button type="button" className="quiet" disabled={groups.length>=8}
        onClick={()=>change({groups:[...groups,group('Вариант '+letter(groups.length))]})}><Icon name="plus"/>Добавить группу</button>}
    </div>
    <p>Набор действует в каждом новом онлайн-матче. Оружие выдаётся на время боя на первом уровне. Инвентарь игрока сохраняется.</p>
    <fieldset className="abKits" disabled={closed}>{groups.map((g,i)=>{
      const w=weapon(g.weapon)
      return <section key={i} className="abKit">
        <div className="abLine"><b>{letter(i)}</b>
          <input required aria-label={'Название группы '+letter(i)} value={g.name} maxLength={40} onChange={e=>update(i,{name:e.target.value})}/>
          <strong>{audience(count(i))}</strong>
          {groups.length>2&&<button type="button" className="quiet remove" aria-label={'Удалить группу '+letter(i)} onClick={()=>drop(i)}><Icon name="trash"/></button>}
        </div>
        <div className="abStock">{Object.entries(resources).map(([key,title])=>
          <label key={key}>{title}<input type="number" aria-label={title+' '+letter(i)} min="0" max="1000000" step="1" required
            value={g[key]} onChange={e=>update(i,{[key]:e.target.value===''?'':Number(e.target.value)})}/></label>)}</div>
        <div className="abLine abGear">
          <img alt="" src={'/v1/weapons/media/'+g.weapon+'.png'}/>
          <div><label>Оружие<select value={g.weapon} required onChange={e=>update(i,{weapon:e.target.value})}>
            {catalog.map(item=><option key={item.Id} value={item.Id}>{item.Name} — {rarity[item.Rarity]}</option>)}
          </select></label>
          {w&&<small>Урон {w.Damage} / дальность {w.Range.toLocaleString('ru-RU')} м</small>}</div>
        </div>
      </section>
    })}</fieldset>
    <div className="abLine"><h2>Распределение игроков</h2><small>Показано {visible.length} из {players.length}</small></div>
    <div className="abDirectory">
      <div className="abTools" onKeyDown={e=>{if(e.key==='Enter'&&e.target.type==='search')e.preventDefault()}}>
        <input aria-label="Найти игрока" type="search" value={query} placeholder="Логин, ник или UUID" onChange={e=>{search(e.target.value);check([])}}/>
        <select aria-label="Отбор игроков" value={scope} onChange={e=>{filter(e.target.value);check([])}}>
          <option value="all">Все игроки</option><option value="free">Свободные</option><option value="members">Участники теста</option>{opts}
        </select>
        {!closed&&<><select aria-label="Назначить выбранных" value="none" disabled={!marked.length}
          onChange={e=>assign(marked,e.target.value)}><option value="none" disabled>Назначить ({marked.length})</option>
          {opts}<option value="">Снять назначение</option></select>
        <button type="button" className="secondary" disabled={!marked.length} onClick={()=>assign(marked,'balance')}>Распределить поровну</button></>}
      </div>
      <div className="abList">
        <div className="abPerson abHead">
          <input type="checkbox" aria-label="Выбрать всех найденных" disabled={closed||!editable.length}
            checked={!!editable.length&&marked.length===editable.length} onChange={e=>check(e.target.checked?editable.map(p=>p.id):[])}/>
          <span>Игрок</span><span>Круг</span><span>Группа</span>
        </div>
        {!visible.length&&<p>По этому запросу игроков нет.</p>}
        {visible.map(p=><div className="abPerson" key={p.id}>
          <input type="checkbox" disabled={closed||(other.has(p.id)&&members[p.id]==null)} checked={marked.includes(p.id)}
            onChange={e=>check(e.target.checked?[...checked,p.id]:checked.filter(id=>id!==p.id))} aria-label={'Выбрать '+(p.login||p.id)}/>
          <div>{p.login||p.name}{p.login&&<span> / {p.name}</span>}<small>{p.id}</small></div>
          <span>{p.stage}</span>
          {other.has(p.id)&&members[p.id]==null?<small>В тесте «{other.get(p.id)}»</small>:
          <select aria-label={'Группа '+(p.login||p.id)} value={members[p.id]??''} disabled={closed} onChange={e=>assign([p.id],e.target.value)}>
            <option value="">Не участвует</option>{opts}</select>}
        </div>)}
      </div>
    </div>
    <h2>Результаты по версиям</h2>
    <p>Учитывается первый матч каждого игрока, подтверждённый сервером в этой версии. Доля побед считается по завершённым матчам. Нажмите «Обновить», чтобы получить новые итоги.</p>
    {!draft.results.length?<small>Пока нет подтверждённых матчей.</small>:<div className="abReport"><table>
      <thead><tr>{['Версия','Группа','Дерево / камень / железо','Оружие','Стартов','Итогов','Побед','Доля побед'].map(x=><th key={x}>{x}</th>)}</tr></thead>
      <tbody>{draft.results.map(r=><tr key={r.version+'-'+r.group}><td>{r.version}</td><td>{letter(r.group)} — {r.kit.name}</td>
        <td>{r.kit.wood} / {r.kit.stone} / {r.kit.iron}</td><td>{weapon(r.kit.weapon)?.Name||r.kit.weapon}</td>
        <td>{r.starts}</td><td>{r.completed}</td><td>{r.wins}</td><td>{r.completed?(100*r.wins/r.completed).toFixed(1)+' %':'—'}</td></tr>)}</tbody>
    </table></div>}
    <a href="/analytics/superset/dashboard/vatican-starter/" target="_blank" rel="noreferrer">Первоначальный пилот в Superset ↗</a>
  </div>
}
