import { QueryCache, QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { BrowserRouter } from 'react-router'
import { Toaster } from '@/components/ui/sonner'
import { TooltipProvider } from '@/components/ui/tooltip'
import App from './App'
import './index.css'
import { ApiError } from './lib/api'

const client: QueryClient = new QueryClient({
  defaultOptions: { queries: { retry: (n, e) => n < 2 && !(e instanceof ApiError && e.status >= 400 && e.status < 500), staleTime: 10_000 } },
  // Oturum başka yerden kapatıldıysa kullanıcı doğrudan giriş ekranına döner.
  queryCache: new QueryCache({ onError: (e) => { if (e instanceof ApiError && e.status === 401) client.setQueryData(['me'], null) } }),
})

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <QueryClientProvider client={client}>
      <BrowserRouter>
        <TooltipProvider><App /></TooltipProvider>
      </BrowserRouter>
      <Toaster position="top-center" />
    </QueryClientProvider>
  </StrictMode>,
)
