// @vitest-environment jsdom
import {cleanup,fireEvent,render,renderHook,act,waitFor,screen} from '@testing-library/react';
import {QueryClient,QueryClientProvider} from '@tanstack/react-query';
import {afterEach,expect,it,vi} from 'vitest';
import {useSelectorInfiniteScroll} from './useSelectorInfiniteScroll';
import {useSelectorAppendQuery} from './useSelectorAppendQuery';

afterEach(cleanup);
function Panel({fetchNextPage,loading=false,more=true}:{fetchNextPage:()=>void;loading?:boolean;more?:boolean}) {
  const handlers=useSelectorInfiniteScroll({hasNextPage:more,isLoading:loading,fetchNextPage});
  return <div data-testid="lista" {...handlers}>Lista sin desbordamiento</div>;
}
it.each(['rueda','teclado','táctil'])('permite continuar por %s sin descarga automática', action => {
  const fetchNextPage=vi.fn();
  render(<Panel fetchNextPage={fetchNextPage} />);
  expect(fetchNextPage).not.toHaveBeenCalled();
  const list=screen.getByTestId('lista');
  if(action==='rueda')fireEvent.wheel(list,{deltaY:100});
  if(action==='teclado')fireEvent.keyDown(list,{key:'PageDown'});
  if(action==='táctil'){
    fireEvent.touchStart(list,{touches:[{clientY:100}]});
    fireEvent.touchMove(list,{touches:[{clientY:20}]});
  }
  expect(fetchNextPage).toHaveBeenCalledTimes(1);
});
it('respeta carga en curso, fin de datos y dirección del gesto', () => {
  const fetchNextPage=vi.fn();
  const {rerender}=render(<Panel fetchNextPage={fetchNextPage} loading />);
  fireEvent.wheel(screen.getByTestId('lista'),{deltaY:100});
  rerender(<Panel fetchNextPage={fetchNextPage} more={false} />);
  fireEvent.wheel(screen.getByTestId('lista'),{deltaY:100});
  rerender(<Panel fetchNextPage={fetchNextPage} />);
  fireEvent.wheel(screen.getByTestId('lista'),{deltaY:-100});
  expect(fetchNextPage).not.toHaveBeenCalled();
});
it('un error de página conserva los datos y permite reintentar la misma continuación', async () => {
  const client=new QueryClient({defaultOptions:{queries:{retry:false}}});
  let fails=true;
  const fetchPage=vi.fn(async(page:number)=>{
    if(page===2 && fails)throw new Error('Error temporal de prueba');
    return {items:page===1?[{id:'uno'},{id:'dos'}]:[{id:'tres'}],total:3};
  });
  const {result,unmount}=renderHook(()=>useSelectorAppendQuery({queryKeyPrefix:['prueba-selector'],pageSize:2,fetchPage,mapToSelectorItem:item=>item}),
    {wrapper:({children})=><QueryClientProvider client={client}>{children}</QueryClientProvider>});
  await waitFor(()=>expect(result.current.data).toHaveLength(2));
  await act(async()=>{await result.current.fetchNextPage();});
  expect(result.current.hasNextPage).toBe(true);
  expect(result.current.error?.message).toBe('Error temporal de prueba');
  expect(result.current.data).toHaveLength(2);
  fails=false;
  await act(async()=>{await result.current.fetchNextPage();});
  await waitFor(()=>expect(result.current.data).toHaveLength(3));
  expect(result.current.error).toBeNull();
  expect(fetchPage.mock.calls.map(([page])=>page)).toEqual([1,2,2]);
  unmount();client.clear();
});
