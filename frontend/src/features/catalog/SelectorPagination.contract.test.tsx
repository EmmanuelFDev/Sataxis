// @vitest-environment jsdom
import {act,cleanup,renderHook,waitFor} from '@testing-library/react';
import {QueryClient,QueryClientProvider} from '@tanstack/react-query';
import {afterEach,expect,it,vi} from 'vitest';
import {api} from '@/services/api';
import {useConnectorInfiniteQuery} from '@/features/connectors/hooks/useConnectorInfiniteQuery';
import {usePositionInfiniteQuery} from '@/features/positions/hooks/usePositionInfiniteQuery';
import {usePositionOptionsQuery} from '@/features/positions/hooks/usePositionOptionsQuery';
import {useAccessGovernancePolicyCatalogs} from '@/features/access-governance-policies/hooks/useAccessGovernancePolicyCatalogs';

const clients:QueryClient[]=[];
function wrapper(){
  const client=new QueryClient({defaultOptions:{queries:{retry:false}}});clients.push(client);
  return ({children}:{children:React.ReactNode})=><QueryClientProvider client={client}>{children}</QueryClientProvider>;
}
afterEach(()=>{cleanup();clients.splice(0).forEach(client=>client.clear());vi.restoreAllMocks();});
const id=(n:number)=>`00000000-0000-4000-8000-${String(n).padStart(12,'0')}`;

it.each(['', '   '])('el selector de Conectores sin búsqueda "%s" omite el filtro y permite continuar',async(search)=>{
  const records=Array.from({length:21},(_,n)=>({id:id(n+1),code:`CON${n}`,name:`Conector ${n}`,description:'',status:'Active',
    technicalConnectionId:id(100),technicalConnection:{id:id(100),code:'TC',name:'Conexión',type:'SqlServer',technicalPlatformId:id(200)}}));
  const post=vi.spyOn(api,'post')
    .mockResolvedValueOnce({records:records.slice(0,20),paginationInfo:{page:1,size:20,recordCount:21}})
    .mockResolvedValueOnce({records:records.slice(20),paginationInfo:{page:2,size:20,recordCount:21}});
  const {result}=renderHook(()=>useConnectorInfiniteQuery({search}),{wrapper:wrapper()});
  await waitFor(()=>expect(result.current.connectors).toHaveLength(20));
  await act(async()=>{await result.current.fetchNextPage();});
  await waitFor(()=>expect(result.current.connectors).toHaveLength(21));
  for(const [url,body] of post.mock.calls){
    expect(url).toBe('/api/connectors/search');
    expect(body).not.toHaveProperty('filter');
  }
  expect(result.current.hasNextPage).toBe(false);
  expect(result.current.connectors[20].technicalPlatformId).toBe(id(200));
});

it('al quitar Plataforma y búsqueda se retira el filtro anterior del selector',async()=>{
  const post=vi.spyOn(api,'post').mockResolvedValue({records:[],paginationInfo:{page:1,size:20,recordCount:0}});
  const initialProps:{platformId:string|undefined;search:string}={platformId:id(200),search:'Conector'};
  const {result,rerender}=renderHook(({platformId,search}:{platformId:string|undefined;search:string})=>
    useConnectorInfiniteQuery({platformId,search}),{wrapper:wrapper(),initialProps});
  await waitFor(()=>expect(result.current.isLoading).toBe(false));
  rerender({platformId:undefined,search:''});
  await waitFor(()=>expect(result.current.isLoading).toBe(false));
  expect(post).toHaveBeenCalledTimes(2);
  expect(post.mock.calls[1][1]).not.toHaveProperty('filter');
});

it('el selector de Conectores conserva el ámbito de Plataforma aunque no haya búsqueda',async()=>{
  const post=vi.spyOn(api,'post').mockResolvedValue({records:[],paginationInfo:{page:1,size:20,recordCount:0}});
  const {result}=renderHook(()=>useConnectorInfiniteQuery({platformId:id(200)}),{wrapper:wrapper()});
  await waitFor(()=>expect(result.current.isLoading).toBe(false));
  expect(post).toHaveBeenCalledWith('/api/connectors/search',expect.objectContaining({filter:{operator:'AND',
    filters:[{field:'TechnicalConnection.TechnicalPlatformId',operator:'EQUAL',value:id(200)}],groups:[]}}),
    expect.objectContaining({ signal: expect.any(AbortSignal) }));
});

it('el selector sin Plataforma busca por nombre o código y normaliza espacios',async()=>{
  const post=vi.spyOn(api,'post').mockResolvedValue({records:[],paginationInfo:{page:1,size:20,recordCount:0}});
  const {result}=renderHook(()=>useConnectorInfiniteQuery({search:'  SW_SECURITY  '}),{wrapper:wrapper()});
  await waitFor(()=>expect(result.current.isLoading).toBe(false));
  expect(post).toHaveBeenCalledWith('/api/connectors/search',expect.objectContaining({filter:{operator:'AND',filters:[],
    groups:[{operator:'OR',filters:[{field:'Name',operator:'CONTAINS',value:'SW_SECURITY'},
      {field:'Code',operator:'CONTAINS',value:'SW_SECURITY'}],groups:[]}]} }),
    expect.objectContaining({ signal: expect.any(AbortSignal) }));
});

it('el selector de Conectores envía Plataforma y búsqueda al servidor antes de paginar',async()=>{
  const records=Array.from({length:21},(_,n)=>({id:id(n+1),code:`CON${n}`,name:`Conector ${n}`,description:'',status:'Active',
    technicalConnectionId:id(100),technicalConnection:{id:id(100),code:'TC',name:'Conexión',type:'SqlServer',technicalPlatformId:id(200)}}));
  const post=vi.spyOn(api,'post');
  post.mockResolvedValueOnce({records:records.slice(0,20),paginationInfo:{page:1,size:20,recordCount:21}})
    .mockResolvedValueOnce({records:records.slice(20),paginationInfo:{page:2,size:20,recordCount:21}});
  const {result}=renderHook(()=>useConnectorInfiniteQuery({platformId:id(200),search:'Conector'}),{wrapper:wrapper()});
  await waitFor(()=>expect(result.current.connectors).toHaveLength(20));
  await act(async()=>{await result.current.fetchNextPage();});
  await waitFor(()=>expect(result.current.connectors).toHaveLength(21));
  expect(post.mock.calls.map(([url,body])=>({url,body}))).toEqual([1,2].map(page=>({
    url:'/api/connectors/search',body:expect.objectContaining({pagination:{page,size:20},filter:{operator:'AND',
      filters:[{field:'TechnicalConnection.TechnicalPlatformId',operator:'EQUAL',value:id(200)}],
      groups:[{operator:'OR',filters:[{field:'Name',operator:'CONTAINS',value:'Conector'},
        {field:'Code',operator:'CONTAINS',value:'Conector'}],groups:[]}]}})})));
  expect(result.current.hasNextPage).toBe(false);
});

it('el selector de Posiciones por Unidad busca antes de paginar',async()=>{
  const post=vi.spyOn(api,'post').mockResolvedValue({records:[{id:id(5),organizationUnitId:id(1),positionId:id(2),position:{id:id(2),name:'Supervisor Operativo',code:'SUP'}}],
    paginationInfo:{recordCount:1}});
  const {result}=renderHook(()=>usePositionInfiniteQuery({organizationUnitId:id(1),search:'Supervisor'}),{wrapper:wrapper()});
  await waitFor(()=>expect(result.current.positions).toHaveLength(1));
  expect(post).toHaveBeenCalledWith('/api/organizationunitpositions/search',expect.objectContaining({
    filter:{operator:'AND',filters:[{field:'OrganizationUnitId',operator:'EQUAL',value:id(1)}],
      groups:[{operator:'OR',filters:[{field:'Position.Name',operator:'CONTAINS',value:'Supervisor'},
        {field:'Position.Code',operator:'CONTAINS',value:'Supervisor'}],groups:[]}]},pagination:{page:1,size:20},
  }), expect.objectContaining({ signal: expect.any(AbortSignal) }));
  expect(result.current.positions[0].name).toBe('Supervisor Operativo');
});

it('el catálogo de Posiciones por Unidad continúa después de las primeras 200',async()=>{
  const records=Array.from({length:201},(_,n)=>({id:id(n+100),organizationUnitId:id(1),positionId:id(n+500),position:{id:id(n+500),name:`Posición ${n}`,code:`POS${n}`}}));
  const post=vi.spyOn(api,'post').mockResolvedValueOnce({records:records.slice(0,200),paginationInfo:{recordCount:201}})
    .mockResolvedValueOnce({records:records.slice(200),paginationInfo:{recordCount:201}});
  const {result}=renderHook(()=>usePositionOptionsQuery(id(1)),{wrapper:wrapper()});
  await waitFor(()=>expect(result.current.positions).toHaveLength(201));
  expect(post.mock.calls.map(([,body])=>body)).toEqual([1,2].map(page=>expect.objectContaining({pagination:{page,size:200}})));
});

it('los catálogos de políticas no cortan Plataformas, Aplicaciones ni Conectores en la primera página',async()=>{
  const list=vi.spyOn(api,'list').mockImplementation(async(_resource,page=1)=>({
    items:page===1?[{id:id(1),name:'Uno'},{id:id(2),name:'Dos'}]:[{id:id(3),name:'Tres'}],
    total:3,page,pageSize:2,
  }));
  const {result}=renderHook(()=>useAccessGovernancePolicyCatalogs(),{wrapper:wrapper()});
  await waitFor(()=>expect(result.current.platforms).toHaveLength(3));
  expect(result.current.applications).toHaveLength(3);expect(result.current.connectors).toHaveLength(3);
  for(const resource of ['technicalplatforms','applications','connectors/operationallist']){
    expect(list.mock.calls.filter(([name])=>name===resource).map(([,page])=>page)).toEqual([1,2]);
  }
});
