<script setup lang="ts">
import {reactive, ref} from "vue";
import {useRoute, useRouter} from "vue-router";
import {ElMessage, ElNotification, FormInstance, FormRules} from "element-plus";
import {useUserStore} from "@/store/modules/user.ts";
import {reqAccountInfo, reqLogin} from "@/api/user";
import {initDynamicRouter} from "@/router/modules/dynamicRouter.ts";
import {HOME_URL, LOGIN_URL} from "@/config";
import {clearLocalSession} from "@/utils/authSession.ts";

const loading = ref<boolean>(false)

//表单数据
const loginForm = reactive({mobile: '', password: ''})

//引入用户相关的小仓库
const userStore = useUserStore()

//获取路由器
const router = useRouter()
const route = useRoute()

//表单校验
const formRef = ref<FormInstance>()
//校验规则
const rules = reactive<FormRules>({
  mobile: [
    { required: true, message: '请填写手机号码', trigger: ['blur', 'change'] },
    { len: 11, message: '手机号码格式错误', trigger: ['blur', 'change'] },
  ],
  password: [
    { required: true, type:"string", message: '请填写密码', trigger: ['blur', 'change'] },
    { min: 6, max: 16, message: '密码应为 6 ~ 16 个字符', trigger: ['blur', 'change'] },
  ]
})

//登录请求
const login = async () => {
  //表单校验
  const validate = await formRef.value?.validate((valid, fields) => {
    if (!valid) {
      console.log('fields:', fields)
    }
    return
  })

  if(!validate){
    return
  }

  loading.value = true
  try {
    // 登录前先清空任何残留的旧账号会话与动态路由
    clearLocalSession()

    // 1.执行登录接口
    const res = await reqLogin(loginForm)
    if (res.code !== 200) {
      ElMessage.error(res.msg)
      return
    }
    userStore.setToken(res.data.token)

    // 2.获取用户信息
    const accountRes = await reqAccountInfo()
    if (accountRes.code !== 200 || !accountRes.data) {
      clearLocalSession()
      ElMessage.error(accountRes.msg || '获取账号信息失败，请重试')
      return
    }
    userStore.setAccount(accountRes.data)

    // 3.添加动态路由
    await initDynamicRouter()

    // 4.仅在目标路径属于当前账号有效动态路由时才重定向，防止跨账号串页
    const rawRedirect = typeof route.query.redirect === 'string' ? route.query.redirect : ''
    let targetPath = HOME_URL
    if (rawRedirect && rawRedirect.startsWith('/') && !rawRedirect.startsWith('//') && rawRedirect.toLowerCase() !== LOGIN_URL) {
      const resolved = router.resolve(rawRedirect)
      const isNotFound =
        resolved.matched.length === 0 ||
        resolved.matched.some((r) => ['/:pathMatch(.*)*', '/404', '/403', '/500', '/layout'].includes(r.path))
      if (!isNotFound) {
        targetPath = rawRedirect
      }
    }
    await router.push(targetPath)

    ElNotification({
      type: 'success',
      title: '你好',
      message: '欢迎回来'
    })
  } catch (e) {
    ElNotification({
      type: 'error',
      message: (e as Error).message || '登录失败'
    })
  } finally {
    loading.value = false
  }

}

</script>

<template>
  <div class="login_container">
    <el-row>
      <el-col :span="12" :xs="0" class="container_left">
        <div class="logo"></div>
      </el-col>
      <el-col :span="12" :xs="24">
        <el-form
            @submit.prevent="login"
            class="login_form"
            ref="formRef"
            :model="loginForm"
            :rules="rules"
        >
          <h1>你好</h1>
          <h2>欢迎来到 正时WMS</h2>
          <el-form-item prop="mobile">
            <el-input prefix-icon="User" v-model.trim="loginForm.mobile" placeholder="请填写手机号码"></el-input>
          </el-form-item>
          <el-form-item prop="password">
            <el-input prefix-icon="Lock" :show-password="true" v-model.trim="loginForm.password" placeholder="请填写密码"></el-input>
          </el-form-item>
          <el-form-item>
            <el-button :loading="loading" class="login_btn" type="primary" size="default" native-type="submit">登录
            </el-button>
          </el-form-item>
        </el-form>
      </el-col>
    </el-row>
  </div>
</template>

<style scoped lang="scss">
.login_container {
  width: 100%;
  height: 100vh;
  background: url("@/assets/images/background.jpg") no-repeat;
  background-size: cover;
}

.el-row {
  height: 100%;
}

.logo {
  position: relative;
  width: 80%;
  top: 20vh;
  height: 80vh;
  background: url("@/assets/images/team.svg") no-repeat;
  background-size: cover;
}

.login_form {
  position: relative;
  width: 80%;
  top: 30vh;
  background: url("@/assets/images/login_form.png") no-repeat;
  background-size: cover;
  padding: 40px;

  h1 {
    color: white;
    font-size: 40px;
  }

  h2 {
    color: white;
    font-size: 20px;
    margin: 20px 0;
  }
}

.login_btn {
  width: 100%;
}
</style>