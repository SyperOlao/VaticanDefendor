import React, {useState} from 'react'

const rarity=['Обычное','Редкое','Эпическое','Легендарное']
const attack={
  Damage:'Урон', AttackInterval:'Интервал атак, с', Range:'Дальность',
  HalfWidth:'Половина ширины удара', TipWidthScale:'Ширина у края, ×'
}
const progression={
  MaximumLevel:'Максимальный уровень', ExperiencePerLevel:'Опыт на уровень',
  ExperiencePerRun:'Опыт за забег', DamagePerLevel:'Урон за уровень, %', SpeedPerLevel:'Скорость за уровень, %'
}
const dash={
  DashDamageMultiplier:'Урон, ×', DashDistance:'Дистанция рывка',
  DashRange:'Дальность удара', DashDuration:'Длительность, с'
}
const special={
  SpecialDamageMultiplier:'Урон, ×', SpecialRadius:'Радиус', SpecialDistance:'Дистанция',
  SpecialDuration:'Длительность, с', SpecialCooldown:'Перезарядка, с', SpecialPush:'Отталкивание',
  LaunchHeight:'Высота подброса', JumpHeight:'Высота прыжка',
  FinishDamageMultiplier:'Финальный урон, ×', FinishRadius:'Радиус финального удара'
}
const defense={
  DefenseDuration:'Длительность, с', DefenseRadius:'Радиус', DefensePush:'Отталкивание',
  DefenseShield:'Прочность щита', DefenseHealing:'Лечение', DefenseStamina:'Выносливость',
  DefenseDamageBonus:'Бонус урона, %', DefenseDamageDuration:'Время бонуса, с', DefensePulse:'Интервал импульсов, с'
}
const integer=['MaximumLevel','ExperiencePerLevel','ExperiencePerRun']
const percent=['DamagePerLevel','SpeedPerLevel']
const display=n=>Number.isFinite(n)?n.toLocaleString('ru-RU',{maximumFractionDigits:3}):'—'

export function weaponChanges(saved,draft) {
  const changes={}
  draft.weapons.forEach((row,i)=>{
    const entries=Object.entries(row).filter(([key,value])=>saved.weapons[i][key]!==value)
    if(entries.length) changes[row.Id]=Object.fromEntries(entries)
  })
  return {version:saved.version,changes}
}

function Preview({weapon}) {
  const [level,setLevel]=useState(1)
  const max=weapon.MaximumLevel||1
  const n=Math.max(1,Math.min(level,max))
  const damage=weapon.Damage*(1+weapon.DamagePerLevel*(n-1))
  const speed=(1+weapon.SpeedPerLevel*(n-1))/weapon.AttackInterval
  return <section className="preview">
    <img src={weapon.IconUrl} alt=""/>
    <label>Уровень {n} из {max}
      <input type="range" min="1" max={max} value={n} onChange={e=>setLevel(Number(e.target.value))}/>
    </label>
    <div><small>Урон за удар</small><strong>{display(damage)}</strong></div>
    <div><small>Атак в секунду</small><strong>{display(speed)}</strong></div>
    <div><small>Урон в секунду</small><strong>{display(speed*damage)}</strong></div>
  </section>
}

export function WeaponStats({draft,saved,change}) {
  const [selected,choose]=useState('sword.common')
  const rows=draft.weapons
  const weapon=rows.find(w=>w.Id===selected)||rows[0]
  const {changes}=weaponChanges(saved,draft)
  const modified=Object.keys(changes)
  const update=patch=>change({weapons:rows.map(w=>w===weapon?{...w,...patch}:w)})
  const models=[...new Set(rows.map(w=>w.ModelIndex))].sort()
  const variants=rows.filter(w=>w.ModelIndex===weapon.ModelIndex).sort((a,b)=>a.Rarity-b.Rarity)
  function option(item,label,active,edited){
    return <button key={item.Id} type="button" aria-pressed={active} onClick={e=>{
      if(e.currentTarget.form.reportValidity())choose(item.Id)
    }}>{label}{edited&&<span aria-label="Изменено"> •</span>}</button>
  }
  function fields(group) {
    return <div className="statFields">{Object.entries(group).map(([key,title])=>{
      const whole=integer.includes(key), scale=percent.includes(key)?100:1
      const required=key in attack||key in dash||key==='SpecialCooldown'||key==='MaximumLevel'||key==='ExperiencePerLevel'
        ||(key==='SpecialDuration'&&weapon.SpecialAbility!==0)
        ||(['DefenseRadius','DefenseDuration'].includes(key)&&weapon.DefenseAbility!==0)
      const step=whole?1:0.000001*scale
      return <label key={key}>{title}
        <input type="number" name={key} required min={required?step:0} max={1000000*scale}
          step={whole?1:scale===100?'0.0001':'0.000001'}
          value={weapon[key]===''?'':Number((weapon[key]*scale).toFixed(scale===100?4:6))}
          onChange={e=>update({[key]:e.target.value===''?'':Number((Number(e.target.value)/scale).toFixed(8))})}/>
      </label>
    })}</div>
  }
  return <div className="weaponStats">
    <div className="pick">
      <div className="segments" role="group" aria-label="Тип оружия">{models.map(m=>{
        const items=rows.filter(w=>w.ModelIndex===m)
        const item=items.find(w=>w.Rarity===weapon.Rarity)||items[0]
        return option(item,item.Name,m===weapon.ModelIndex,items.some(w=>changes[w.Id]))
      })}</div>
      <div className="segments" role="group" aria-label="Редкость">{variants.map(w=>option(w,rarity[w.Rarity],w===weapon,changes[w.Id]))}</div>
    </div>
    <Preview key={weapon.Id} weapon={weapon}/>
    <div className="settings">
      <section><h2>Обычная атака</h2>{fields(attack)}
        <p>Чем меньше интервал, тем быстрее атака. Расчёт выше не учитывает престиж и временные эффекты.</p></section>
      <section><h2>Прокачка</h2>{fields(progression)}
        <p>Опыт за забег получает экипированное оружие. Снижение лимита сохраняет заработанные уровни.</p></section>
      <section><h2>Атакующая способность</h2>
        <label>Приём<select name="SpecialAbility" value={weapon.SpecialAbility} onChange={e=>update({SpecialAbility:Number(e.target.value)})}>
          <option value="0">Без способности</option><option value="1">Стальной вихрь</option>
          <option value="2">Громовой прорыв</option><option value="3">Прыжок раскола</option>
        </select></label>
        {fields(special)}
      </section>
      <section><h2>Защитная способность</h2>
        <label>Приём<select name="DefenseAbility" value={weapon.DefenseAbility} onChange={e=>update({DefenseAbility:Number(e.target.value)})}>
          <option value="0">Без способности</option><option value="4">Защита</option><option value="5">Второе дыхание</option>
        </select></label>
        {fields(defense)}
        <p>Для «Кольца стражей» задайте интервал импульсов. Для «Клинкового заслона» укажите 0 и прочность щита.</p>
      </section>
      <section><h2>Рывок</h2>{fields(dash)}</section>
      <section><h2>Перед публикацией</h2>
        <p>Изменения вступят в силу со следующего забега. При смене приёма проверьте его параметры, они сохраняются.</p>
        <p>{modified.length?'Изменены варианты оружия — '+modified.join(', '):'Все варианты соответствуют опубликованной версии.'}</p>
        <button type="button" className="quiet" disabled={!changes[weapon.Id]}
          onClick={()=>update(saved.weapons.find(w=>w.Id===weapon.Id))}>Отменить правки для {weapon.Id}</button>
      </section>
    </div>
  </div>
}
