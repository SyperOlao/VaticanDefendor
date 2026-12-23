import React, {useEffect, useRef, useState} from 'react'
import {api} from './api'
import {Icon} from './icons'

const format=(value,digits=1)=>value.toLocaleString('ru-RU',{maximumFractionDigits:digits})
const percent=value=>value==null?'—':format(value)+' %'
const storage=data=>data?format(data.used/2**30)+' из '+format(data.total/2**30)+' ГиБ':'Нет данных'
const clock=seconds=>new Date(seconds*1000).toLocaleTimeString('ru-RU')
function uptime(seconds) {
  if(seconds==null)return '—'
  const days=Math.floor(seconds/86400)
  return (days?days+' дн. ':'')+Math.floor(seconds/3600)%24+' ч '+Math.floor(seconds/60)%60+' мин'
}

function Metric({name,tone,value,text,detail}) {
  return <div className={'metric '+tone}>
    <span>{name}</span>
    <strong>{text??percent(value)}</strong>
    <svg viewBox="0 0 100 4" preserveAspectRatio="none" aria-hidden="true">
      {value!=null&&<rect width={value} height="4" fill="currentColor"/>}
    </svg>
    <small>{detail}</small>
  </div>
}

function LoadChart({history}) {
  const end=history.at(-1).at
  const available=history.some(p=>p.cpu!=null||p.memory!=null)
  const x=point=>100*(point.at-end+300)/300
  function series(key) {
    let path='', last=null
    for(const point of history) {
      if(point[key]==null){last=null;continue}
      const command=last&&point.at-last.at<=10?'L':'M'
      path+=command+x(point)+' '+(100-point[key])+' '
      last=point
    }
    return <path className={key} d={path} fill="none" stroke="currentColor"
      strokeWidth="2.5" strokeLinejoin="round" strokeLinecap="round" vectorEffect="non-scaling-stroke"/>
  }
  return <div className="loadChart">
    <div className="loadLegend">
      <h3>Последние 5 минут</h3>
      <span className="cpu">CPU</span><span className="memory">Память</span>
    </div>
    <div className="plot">
      <div className="scale">{[100,75,50,25,0].map(n=><span key={n}>{n} %</span>)}</div>
      <svg viewBox="0 0 100 100" preserveAspectRatio="none" role="img" aria-label="Загрузка процессора и памяти за пять минут">
        {[0,25,50,75,100].map(y=><line key={y} x1="0" x2="100" y1={y} y2={y}
          stroke="var(--line)" vectorEffect="non-scaling-stroke"/>)}
        {series('memory')}{series('cpu')}
      </svg>
      {!available?<small>Нет данных о загрузке</small>:history.length<2&&<small>Собираем первые замеры…</small>}
    </div>
    <div className="timeScale">{[300,240,180,120,60,0].map(s=><span key={s}>{clock(end-s).slice(0,5)}</span>)}</div>
  </div>
}

function Readings({data}) {
  const {history,memory,disk,slots,load}=data
  const last=history.at(-1)
  return <>
    <div className="metrics">
      <Metric name="Процессор" tone="cpu" value={last.cpu}
        detail={last.cpu!=null?'За последние 5 с':history.length<2?'Ожидание замера':'Нет данных'}/>
      <Metric name="Память" tone="memory" value={last.memory} detail={storage(memory)}/>
      <Metric name="Диск API" tone="disk" value={disk?.total?100*disk.used/disk.total:null} detail={storage(disk)}/>
      <Metric name="Занято слотов" tone="slots" text={slots.busy+' / '+slots.total}
        value={slots.total?100*slots.busy/slots.total:null}
        detail={slots.total?('Свободно '+slots.ready+', недоступно '+slots.unavailable):'Нет игровых серверов'}/>
    </div>
    <LoadChart history={history}/>
    <div className="loadDetails">
      <div><small>Средняя нагрузка за 1, 5 и 15 минут</small>
        <b>{load?load.map(n=>format(n,2)).join('  /  '):'—'}</b></div>
      <div><small>Время работы сервера</small><b>{uptime(data.uptime)}</b></div>
    </div>
  </>
}

export function ServerDashboard({close}) {
  const dialog=useRef(null)
  const [data,setData]=useState(null)
  const [error,setError]=useState('')
  const [loading,setLoading]=useState(true)
  const [refresh,reload]=useState(0)
  useEffect(()=>{
    const node=dialog.current
    node.showModal()
    return ()=>node.close()
  },[])
  useEffect(()=>{
    let stopped=false, timer, request
    async function update() {
      if(stopped||document.hidden||request)return
      clearTimeout(timer)
      request=new AbortController()
      const timeout=setTimeout(()=>request.abort(),12000)
      setLoading(true)
      let retry=true
      try {
        const response=await api('/v1/shop-console/server-load','GET',undefined,request.signal)
        if(stopped)return
        setData(response)
        setError('')
      } catch(e) {
        if(stopped)return
        if(e.status===401||e.status===403) {
          retry=false
          setData(null)
          setError('Нет доступа к метрикам. Войдите снова с правами администратора.')
        } else setError('Не удалось обновить показатели. Повторим через 5 секунд.')
      } finally {
        clearTimeout(timeout)
        request=null
        if(!stopped){
          setLoading(false)
          if(retry)timer=setTimeout(update,5000)
        }
      }
    }
    update()
    document.addEventListener('visibilitychange',update)
    return ()=>{
      stopped=true
      clearTimeout(timer)
      request?.abort()
      document.removeEventListener('visibilitychange',update)
    }
  },[refresh])
  const latest=data?.history.at(-1)
  return <dialog className="monitor" ref={dialog} aria-labelledby="server-title" onClose={close}
    onClick={e=>{if(e.target===dialog.current)dialog.current.close()}}>
    <div className="monitorBody">
      <div className="monitorHead">
        <h2 id="server-title"><Icon name="server"/>Нагрузка Sacura</h2>
        <button type="button" className="quiet" aria-label="Закрыть" onClick={()=>dialog.current.close()}><Icon name="close"/></button>
      </div>
      <div className="monitorTools">
        <small>{latest?'Замер в '+clock(latest.at):loading?'Получаем показатели…':'Нет данных'}
          {latest&&!error&&<span>Обновление каждые 5 с</span>}</small>
        <button type="button" className="secondary" disabled={loading} onClick={()=>reload(n=>n+1)}>
          <Icon name="refresh"/>Обновить
        </button>
      </div>
      {error&&<p role="alert">{error}{data&&' Показан последний успешный замер.'}</p>}
      {data&&<Readings data={data}/>}
    </div>
  </dialog>
}
