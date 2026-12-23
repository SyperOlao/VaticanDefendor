let session

async function request(path, method, data, token, signal) {
  const headers = {}
  if (token) headers.Authorization = 'Bearer ' + token
  const upload = data instanceof File
  if (data) headers['Content-Type'] = upload ? data.type : 'application/json'
  const res = await fetch(path, {headers, method, signal, body:upload ? data : JSON.stringify(data),
    cache:'no-store', redirect:'error'})
  if (!res.ok) {
    const {detail} = await res.json().catch(()=>({}))
    throw Object.assign(new Error(), {status:res.status, detail})
  }
  if (res.status !== 204) return res.json()
}

export async function api(path, method='GET', data, signal) {
  try {
    return await request(path,method,data,session.accessToken,signal)
  } catch(e) {
    if (e.status !== 401 || signal?.aborted) throw e
    const previous=session
    const renewed=await request('/v1/auth/refresh','POST',{refreshToken:previous.refreshToken})
    if (session!==previous) throw e
    session=renewed
    return request(path,method,data,session.accessToken,signal)
  }
}

export async function signIn(form) {
  session=await request('/v1/auth/login','POST',{login:form.get('login').trim(),password:form.get('password')})
}

export async function logout() {
  const old = session
  session = null
  if (old) await request('/v1/auth/logout','POST',{allSessions:false},old.accessToken).catch(()=>{})
}

const offersPath='/v1/admin/shop/offers'
export async function listOffers() {
  const result=[]
  let cursor
  do {
    const page=await api(offersPath+'?limit=100'+(cursor?'&after='+encodeURIComponent(cursor):''))
    result.push(...page.offers)
    cursor=page.nextCursor
  } while (cursor)
  return result
}

export async function saveOffer(row,file) {
  const {id,revision,weaponConfigurationId,title,price,purchaseLimit,available,unavailableReason,imageKey}=row
  const data={weaponConfigurationId,title:title.trim(),price,purchaseLimit,available,
    unavailableReason:available?'':unavailableReason,imageKey}
  if(file) data.imageKey=(await api('/v1/admin/shop/images','POST',file)).imageKey
  return revision ? api(offersPath+'/'+id,'PUT',{...data,expectedRevision:revision})
    : api(offersPath,'POST',{...data,id})
}

export function deleteOffer(row) {
  return api(offersPath+'/'+row.id+'?expectedRevision='+row.revision,'DELETE')
}
