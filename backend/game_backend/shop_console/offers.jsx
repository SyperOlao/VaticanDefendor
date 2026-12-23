import React, {useEffect,useState} from 'react'
import {Icon} from './icons'

const rarity=['Обычное','Редкое','Эпическое','Легендарное']
export const newOffer=()=>({id:'',title:'',weaponConfigurationId:'',available:true,unavailableReason:'',
  price:0,purchaseLimit:0,imageKey:null})

function Art({item,file}) {
  const [preview,setPreview]=useState()
  useEffect(()=>{
    if (!file) return
    const url=URL.createObjectURL(file)
    setPreview(url)
    return ()=>URL.revokeObjectURL(url)
  },[file])
  const src=file ? preview : item.imageUrl || (item.weaponConfigurationId && '/v1/weapons/media/'+item.weaponConfigurationId+'.png')
  return src ? <img src={src} alt=""/> : <span aria-hidden="true">+</span>
}

export function Offers({rows,catalog,draft,select,change,file,attach,remove}) {
  const [query,search]=useState('')
  const visible=rows.filter(row=>[row.title,row.weaponConfigurationId,row.id].join(' ').toLowerCase().includes(query.trim().toLowerCase()))
  function amount(label,key) {
    return <label>{label}<input type="number" step="1" min="0" max={Number.MAX_SAFE_INTEGER}
      required value={draft[key]} onChange={e=>change({[key]:e.target.value===''?'':Number(e.target.value)})}/></label>
  }
  return <div className="offerGrid">
    <section className="list">
      <div className="lootTitle"><h2>Товары ({rows.length})</h2>
        <button type="button" onClick={()=>select(newOffer())}><Icon name="plus"/>Добавить</button></div>
      <input type="search" aria-label="Поиск товаров" placeholder="Название или ID" value={query} onChange={e=>search(e.target.value)}/>
      <div className="choices">{visible.map(row=>
        <button type="button" key={row.id} aria-pressed={row.id===draft.id&&!!draft.revision}
          onClick={()=>select(row)}><Art item={row}/><span>{row.title}<small>{row.available?row.weaponConfigurationId:'Снят с продажи'}</small></span>
          <strong>{row.price}</strong></button>)}</div>
      {!visible.length&&<p>{rows.length?'Совпадений нет':'Добавьте первый товар.'}</p>}
    </section>
    <section className="offer" key={draft.revision?draft.id:'create'}>
      <div className="lootTitle"><h2>{draft.revision?'Карточка товара':'Новый товар'}</h2>
        {draft.revision&&<button type="button" className="quiet danger" onClick={remove}><Icon name="trash"/>Удалить</button>}</div>
      <div className="pair"><label>Название<input required maxLength={80} pattern=".*\S.*" value={draft.title}
        onChange={e=>change({title:e.target.value})}/></label>
        <label>ID товара<input required maxLength={64} readOnly={!!draft.revision} value={draft.id}
          pattern="[a-z0-9_.\-]{1,64}" title="Латинские строчные буквы, цифры, точка, дефис или подчёркивание"
          onChange={e=>change({id:e.target.value})}/></label></div>
      <label>Оружие<select required value={draft.weaponConfigurationId}
        onChange={e=>change({weaponConfigurationId:e.target.value})}>
        <option value="">Выберите оружие</option>
        {catalog.map(w=><option key={w.Id} value={w.Id}>{w.Name} — {rarity[w.Rarity]} ({w.Id})</option>)}
      </select></label>
      <div className="pair">{amount('Цена в престиже','price')}{amount('Лимит на игрока','purchaseLimit')}</div>
      <p>При цене 0 товар бесплатный. Лимит 0 разрешает любое число покупок.</p>
      <label className="toggle"><input type="checkbox" checked={draft.available}
        onChange={e=>change({available:e.target.checked})}/>В продаже</label>
      {!draft.available&&<label>Код причины отключения<input placeholder="TemporarilyUnavailable" pattern="[A-Za-z][A-Za-z0-9]*"
        maxLength={64} value={draft.unavailableReason} onChange={e=>change({unavailableReason:e.target.value})}/></label>}
      <div className="art"><Art item={draft} file={file}/><div>
        <label className="upload"><Icon name="publish"/>{draft.imageKey||file?'Заменить изображение':'Выбрать изображение'}
          <input key={file?'selected':'none'} type="file" accept="image/png,image/jpeg"
          onChange={e=>{const f=e.target.files[0];if(!f)return
            if(!['image/png','image/jpeg'].includes(f.type)||f.size>8388608){
              alert('Выберите PNG или JPEG размером до 8 МБ.');e.target.value='';return
            }
            attach(f)
          }}/></label>
        <small>{file?file.name:'PNG или JPEG до 8 МБ, максимум 4096 × 4096'}</small>
        {(draft.imageKey||file)&&<button type="button" className="quiet" onClick={()=>{
          if(file) attach(null)
          else change({imageKey:null,imageUrl:null})
        }}>{file?'Отменить замену':'Убрать иллюстрацию'}</button>}</div></div>
    </section>
  </div>
}
