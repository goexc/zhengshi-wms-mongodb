import { createApp } from "vue";
import { setupElementPlus } from "@/plugins/element-plus";
//svg插件需要配置代码
import "virtual:svg-icons-register";
//引入自定义插件对象：注册整个项目全局组件
import globalComponent from "@/components";
//引入模板的全局样式
import "@/styles/index.scss";
import App from "./App.vue";
import router from "@/router";
import pinia from "@/store";
// font css
import "@/assets/fonts/font.scss";

// 全局指令
import directives from "@/directives/index";

const app = createApp(App);

app.use(setupElementPlus);

//安装自定义插件：注册全局组件
app.use(globalComponent);

//安装仓库
app.use(pinia);

//全局指令
app.use(directives);

// 在 router 准备就绪后再挂载应用程序
//注册模板路由
app.use(router);

app.mount("#app");
