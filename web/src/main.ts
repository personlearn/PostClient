import { createApp } from 'vue'
import { createPinia } from 'pinia'
import ElementPlus from 'element-plus'
import zhCn from 'element-plus/es/locale/lang/zh-cn'
import 'element-plus/dist/index.css'
import './styles.css'
import App from './App.vue'
import router from './router'
import { useProjectStore } from './stores/project'

const app = createApp(App)
const pinia = createPinia()
app.use(pinia)
window.addEventListener('postclient-session-expired', () => {
  useProjectStore(pinia).reset()
  if (router.currentRoute.value.name !== 'login') {
    void router.replace({ name: 'login', query: { redirect: router.currentRoute.value.fullPath } })
  }
})
app.use(router)
app.use(ElementPlus, { locale: zhCn })
app.mount('#app')
