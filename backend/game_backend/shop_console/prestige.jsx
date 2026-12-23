import React from 'react'

const targets={HERO:'Герой',ARCHER:'Лучник',WALL:'Стена'}
const stats={MOVE_SPEED:'Скорость движения',ATTACK_SPEED:'Скорость атаки',ATTACK_DAMAGE:'Урон',HEALTH:'Здоровье'}

export function Prestige({draft,change}) {
  const {upgrades,disabled,rates}=draft
  function modify(item,levels) {
    change({upgrades:upgrades.map(u=>u===item?{...u,levels}:u)})
  }
  function card(item) {
    const {code,levels}=item
    const enabled=!disabled.includes(code)
    const update=(row,patch)=>modify(item,levels.map(x=>x===row?{...x,...patch}:x))
    const last=levels[levels.length-1]
    return <section key={code} aria-label={targets[item.target]+' — '+stats[item.stat]}>
      <div className="lootTitle"><h3>{stats[item.stat]}</h3>
        <label className="toggle"><input type="checkbox" checked={enabled} onChange={()=>
          change({disabled:enabled?[...disabled,code]:disabled.filter(x=>x!==code)})}/>{enabled?'В продаже':'Скрыто'}</label></div>
      <div className="level head"><span>Ур.</span><span>Цена в престиже</span><span>Бонус, %</span></div>
      {levels.map((row,i)=><div className="level" key={row.level}>
        <strong>{row.level}</strong>
        <input aria-label={'Цена уровня '+row.level} type="number" step="1" min="1" max={Number.MAX_SAFE_INTEGER}
          required value={row.cost} onChange={e=>update(row,{cost:e.target.value===''?'':Number(e.target.value)})}/>
        <input aria-label={'Бонус уровня '+row.level} type="number" step="0.0001" max="500" required
          min={i?Number((Number(levels[i-1].modifierValue)*100+0.0001).toFixed(4)):0.0001}
          value={row.modifierValue===''?'':Number((Number(row.modifierValue)*100).toFixed(4))}
          onChange={e=>update(row,{modifierValue:e.target.value===''?'':(Number(e.target.value)/100).toFixed(6)})}/>
      </div>)}
      <div className="levelActions">
        {levels.length<5&&<button type="button" className="quiet" onClick={()=>modify(item,[...levels,{
          level:levels.length+1, cost:last.cost, modifierValue:Math.min(5,Number(last.modifierValue)+0.05).toFixed(6)
        }])}>+ Уровень</button>}
        {levels.length>1&&<button type="button" className="quiet" onClick={()=>modify(item,levels.slice(0,-1))}>Убрать уровень {levels.length}</button>}
      </div>
    </section>
  }
  const rewards=Object.entries(rates).flatMap(([mode,values])=>Object.entries(values).map(([id,value])=>
    <label key={mode+id}>{mode==='local'?'Локальный режим':'Сервер'}<small>{id}</small>
      <input type="number" min={mode==='local'?0:1} max={1000000} step="1" required value={value}
        onChange={e=>change({rates:{...rates,[mode]:{...values,[id]:e.target.value===''?'':Number(e.target.value)}}})}/>
    </label>))
  return <div className="prestige">
    <p>Бонус уровня заменяет предыдущий. Введите растущие значения до 500 %. Купленные бонусы сохраняются.</p>
    {Object.entries(targets).map(([target,name])=>{
      const items=upgrades.filter(u=>u.target===target)
      return items.length>0&&<div key={target}><h2>{name}</h2><div className="settings">{items.map(card)}</div></div>
    })}
    {rewards.length>0&&<section className="rates"><h2>Престиж за победу</h2>
      <p>Награда за один уровень церкви для каждой версии игры. Изменения действуют со следующего забега.</p>
      <div className="settings">{rewards}</div>
    </section>}
  </div>
}
