let session

const browserPath = '/v1/auth/browser/'
const signedOutKey = 'vatican.shopConsole.signedOut'

async function request(path, method, data, token, signal) {
  const headers = path.startsWith(browserPath) ? {'X-VD-Console':'1'} : {}
  if (token) headers.Authorization = 'Bearer ' + token
  const upload = data instanceof File
  if (data) headers['Content-Type'] = upload ? data.type : 'application/json'
  const res = await fetch(path, {headers, method, signal, body:upload ? data : JSON.stringify(data),
    cache:'no-store', redirect:'error', credentials:'same-origin', keepalive:path.startsWith(browserPath)})
  if (!res.ok) {
    const {detail} = await res.json().catch(()=>({}))
    throw Object.assign(new Error(), {status:res.status, detail})
  }
  if (res.status !== 204) return res.json()
}

// A refresh token is single-use. Serialize cookie changes across tabs too.
let pending = Promise.resolve()
function changeSession(action) {
  const next = pending.then(()=>navigator.locks
    ? navigator.locks.request('vatican.shopConsole.auth', action) : action())
  pending = next.catch(()=>{})
  return next
}

function signedOut() {
  try { return localStorage.getItem(signedOutKey)==='1' } catch { return false }
}

export function restore(previous = null) {
  return changeSession(async()=>{
    if (signedOut()) return false
    if (previous && session !== previous) return session?.accountId === previous.accountId
    const next = await request(browserPath+'refresh','POST')
    // Never replay an edit on behalf of a different account from another tab.
    if (!next || signedOut() || (previous && next.accountId !== previous.accountId)) {
      session = null
      return false
    }
    session = next
    return true
  })
}

export async function api(path, method='GET', data, signal) {
  const current = session
  if (!current || signedOut()) throw Object.assign(new Error(), {status:401})
  try {
    return await request(path,method,data,current.accessToken,signal)
  } catch(e) {
    if (e.status !== 401 || signal?.aborted || !await restore(current) || !session) throw e
    return request(path,method,data,session.accessToken,signal)
  }
}

export function signIn(form) {
  return changeSession(async()=>{
    session = await request(browserPath+'login','POST',{login:form.get('login').trim(),password:form.get('password')})
    try { localStorage.removeItem(signedOutKey) } catch { /* Storage is optional. */ }
  })
}

export function logout() {
  session = null
  // Block auto-login even when offline and the server cannot clear its HttpOnly cookie.
  try { localStorage.setItem(signedOutKey,'1') } catch { /* Storage is optional. */ }
  return changeSession(()=>request(browserPath+'logout','POST'))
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
