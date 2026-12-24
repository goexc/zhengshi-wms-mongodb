<script setup lang="ts">
import { computed, reactive, ref } from "vue";
import { useRoute, useRouter } from "vue-router";
import { ElMessage, ElNotification, type FormInstance, type FormRules } from "element-plus";
import { useUserStore } from "@/store/modules/user.ts";
import useSettingStore from "@/store/modules/setting.ts";
import { reqAccountInfo, reqLogin } from "@/api/user";
import { initDynamicRouter } from "@/router/modules/dynamicRouter.ts";
import { HOME_URL, LOGIN_URL } from "@/config";
import setting from "@/setting";
import { clearLocalSession } from "@/utils/authSession.ts";

const loading = ref<boolean>(false);

const loginForm = reactive({ mobile: "", password: "" });

const userStore = useUserStore();
const settingStore = useSettingStore();
const router = useRouter();
const route = useRoute();

const isDark = computed(() => settingStore.theme === "dark");
const toggleTheme = () => {
  settingStore.changeTheme(!isDark.value);
};

const formRef = ref<FormInstance>();
const rules = reactive<FormRules>({
  mobile: [
    { required: true, message: "请填写手机号码", trigger: ["blur", "change"] },
    { len: 11, message: "手机号码格式错误", trigger: ["blur", "change"] },
  ],
  password: [
    { required: true, type: "string", message: "请填写密码", trigger: ["blur", "change"] },
    { min: 6, max: 16, message: "密码应为 6 ~ 16 个字符", trigger: ["blur", "change"] },
  ],
});

const login = async () => {
  const validate = await formRef.value?.validate(() => {});
  if (!validate) {
    return;
  }

  loading.value = true;
  try {
    // 登录前先清空任何残留的旧账号会话与动态路由
    clearLocalSession();

    // 1. 执行登录接口
    const res = await reqLogin(loginForm);
    if (res.code !== 200) {
      ElMessage.error(res.msg);
      return;
    }
    userStore.setToken(res.data.token);

    // 2. 获取用户信息
    const accountRes = await reqAccountInfo();
    if (accountRes.code !== 200 || !accountRes.data) {
      clearLocalSession();
      ElMessage.error(accountRes.msg || "获取账号信息失败，请重试");
      return;
    }
    userStore.setAccount(accountRes.data);

    // 3. 添加动态路由
    await initDynamicRouter();

    // 4. 仅在目标路径属于当前账号有效动态路由时才重定向，防止跨账号串页
    const rawRedirect = typeof route.query.redirect === "string" ? route.query.redirect : "";
    let targetPath = HOME_URL;
    if (
      rawRedirect &&
      rawRedirect.startsWith("/") &&
      !rawRedirect.startsWith("//") &&
      rawRedirect.toLowerCase() !== LOGIN_URL
    ) {
      const resolved = router.resolve(rawRedirect);
      const isNotFound =
        resolved.matched.length === 0 ||
        resolved.matched.some((r) =>
          ["/:pathMatch(.*)*", "/404", "/403", "/500", "/layout"].includes(r.path),
        );
      if (!isNotFound) {
        targetPath = rawRedirect;
      }
    }
    await router.push(targetPath);

    ElNotification({
      type: "success",
      title: "欢迎回来",
      message: `${accountRes.data.name || "同事"}，已进入正时 WMS 工作台`,
    });
  } catch (e) {
    ElNotification({
      type: "error",
      message: (e as Error).message || "登录失败",
    });
  } finally {
    loading.value = false;
  }
};
</script>

<template>
  <div class="login-shell">
    <!-- 左侧：深松墨绿实体账房品牌画布 -->
    <section class="login-brand-pane" aria-hidden="true">
      <div class="brand-grid-overlay"></div>
      <div class="brand-content">
        <div class="brand-header">
          <div class="brand-logo-badge">
            <img :src="setting.logo" :alt="setting.title" class="brand-logo-img" />
          </div>
          <div>
            <div class="brand-name">正时 WMS</div>
            <div class="brand-tagline">工业仓储 · 凭证账簿管理系统</div>
          </div>
        </div>

        <!-- 实体黄联单据视觉示意 -->
        <div class="voucher-showcase">
          <div class="showcase-bar">
            <span class="showcase-chip">销售出库 · 复写黄联</span>
            <span class="showcase-serial">NO. O-202612-0088</span>
          </div>
          <div class="showcase-body">
            <div class="showcase-head">
              <span class="showcase-stamp">已核价</span>
              <span class="showcase-title">出库单</span>
              <span class="showcase-date">A5 带码签收</span>
            </div>
            <div class="showcase-table">
              <div class="showcase-row showcase-row-head">
                <span>货物型号 / 规格</span>
                <span>数量</span>
                <span>金额</span>
              </div>
              <div class="showcase-row">
                <span>M8×25 内六角螺栓 · 304</span>
                <span>2,000 个</span>
                <span class="showcase-num">¥ 1,680.00</span>
              </div>
              <div class="showcase-row">
                <span>M10 法兰螺母 · 8.8 级</span>
                <span>1,500 个</span>
                <span class="showcase-num">¥ 945.00</span>
              </div>
              <div class="showcase-row showcase-row-foot">
                <span>价税合计（人民币大写）</span>
                <span>3,500</span>
                <span class="showcase-total">¥ 2,625.00</span>
              </div>
            </div>
          </div>
        </div>

        <ul class="brand-pillars">
          <li>
            <span class="pillar-dot"></span>
            <span>极速开单三步向导，直连 A5 激光带码送货单打印</span>
          </li>
          <li>
            <span class="pillar-dot"></span>
            <span>出入库黄联纸单归档与 A4 横向财务对账报表</span>
          </li>
          <li>
            <span class="pillar-dot"></span>
            <span>进销项发票、客户承兑与往来应收应付实时核算</span>
          </li>
        </ul>
      </div>
    </section>

    <!-- 右侧：纯净纸面登录区 -->
    <section class="login-form-pane">
      <div class="form-pane-top">
        <button
          type="button"
          class="login-theme-btn"
          :aria-label="isDark ? '切换为日间案台' : '切换为护眼夜间模式'"
          @click="toggleTheme"
        >
          <span aria-hidden="true">{{ isDark ? "☾" : "☀" }}</span>
          <span>{{ isDark ? "护眼夜间" : "日间案台" }}</span>
        </button>
      </div>

      <div class="login-card-wrap">
        <div class="mobile-brand">
          <div class="mobile-logo-badge">
            <img :src="setting.logo" :alt="setting.title" class="mobile-logo-img" />
          </div>
          <div>
            <div class="mobile-title">正时 WMS</div>
            <div class="mobile-sub">工业仓储 · 凭证账簿工作台</div>
          </div>
        </div>

        <div class="login-card">
          <div class="login-card-accent" aria-hidden="true"></div>
          <div class="login-card-inner">
            <div class="login-heading">
              <h1>登录工作台</h1>
              <p>使用已授权的员工手机号与密码进入正时 WMS</p>
            </div>

            <el-form
              ref="formRef"
              :model="loginForm"
              :rules="rules"
              label-position="top"
              size="large"
              class="login-form"
              @submit.prevent="login"
            >
              <el-form-item label="手机号码" prop="mobile">
                <el-input
                  v-model.trim="loginForm.mobile"
                  prefix-icon="User"
                  maxlength="11"
                  autocomplete="username"
                  placeholder="请输入 11 位手机号码"
                />
              </el-form-item>

              <el-form-item label="登录密码" prop="password">
                <el-input
                  v-model.trim="loginForm.password"
                  prefix-icon="Lock"
                  :show-password="true"
                  autocomplete="current-password"
                  placeholder="请输入登录密码"
                />
              </el-form-item>

              <el-form-item class="submit-item">
                <el-button
                  :loading="loading"
                  class="login-btn"
                  type="primary"
                  size="large"
                  native-type="submit"
                >
                  {{ loading ? "正在验证身份..." : "登录工作台" }}
                </el-button>
              </el-form-item>
            </el-form>
          </div>
        </div>

        <footer class="login-foot">正时 WMS · 内部仓储与往来财务管理平台</footer>
      </div>
    </section>
  </div>
</template>

<style scoped lang="scss">
.login-shell {
  display: grid;
  grid-template-columns: minmax(420px, 1.15fr) minmax(380px, 1fr);
  min-height: 100vh;
  color: var(--zs-ink);
  background-color: var(--zs-canvas);
}

/* 左侧：深松墨绿品牌叙事画布 */
.login-brand-pane {
  position: relative;
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 48px 52px;
  overflow: hidden;
  color: #edf5f1;
  background: linear-gradient(155deg, #1b3b31 0%, #18342b 52%, #112620 100%);
  border-right: 1px solid rgb(233 196 106 / 18%);
}

.brand-grid-overlay {
  position: absolute;
  inset: 0;
  pointer-events: none;
  background-image:
    linear-gradient(rgb(207 224 216 / 5%) 1px, transparent 1px),
    linear-gradient(90deg, rgb(207 224 216 / 5%) 1px, transparent 1px);
  background-size: 36px 36px;
}

.brand-content {
  position: relative;
  z-index: 1;
  display: flex;
  flex-direction: column;
  gap: 32px;
  width: 100%;
  max-width: 500px;
}

.brand-header {
  display: flex;
  gap: 14px;
  align-items: center;
}

.brand-logo-badge {
  display: inline-flex;
  flex-shrink: 0;
  align-items: center;
  justify-content: center;
  width: 48px;
  height: 48px;
  background-color: rgb(255 255 255 / 94%);
  border: 1px solid rgb(255 255 255 / 28%);
  border-radius: 12px;
  box-shadow: 0 6px 18px rgb(6 18 14 / 28%);
}

.brand-logo-img {
  display: block;
  width: 36px;
  height: 36px;
  object-fit: contain;
}

.brand-name {
  font-size: 26px;
  font-weight: 800;
  line-height: 1.2;
  color: #f7fbf9;
  letter-spacing: 0.05em;
}

.brand-tagline {
  margin-top: 4px;
  font-size: 13px;
  color: #a9c4b8;
  letter-spacing: 0.08em;
}

/* 微缩黄联纸单视觉焦点 */
.voucher-showcase {
  overflow: hidden;
  color: #111827;
  background: linear-gradient(180deg, #fef9de 0%, #fdf6d3 55%, #fbf0bd 100%);
  border: 1.5px solid #1b56a8;
  border-radius: 4px;
  box-shadow: 0 18px 42px rgb(6 18 14 / 38%);
}

.showcase-bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 8px 14px;
  font-size: 12px;
  background-color: #fffceb;
  border-bottom: 1.5px dashed #467bc2;
}

.showcase-chip {
  padding: 2px 8px;
  font-weight: 600;
  color: #144080;
  background-color: rgb(27 86 168 / 8%);
  border: 1px solid rgb(27 86 168 / 38%);
  border-radius: 2px;
}

.showcase-serial {
  font-family: var(--zs-font-num);
  font-weight: 700;
  color: #c62828;
}

.showcase-body {
  padding: 14px 16px 16px;
}

.showcase-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 12px;
}

.showcase-stamp {
  padding: 2px 8px;
  font-family: var(--zs-font-serif);
  font-size: 12px;
  font-weight: 700;
  color: #1e7e45;
  letter-spacing: 1px;
  border: 1.5px solid #1e7e45;
  border-radius: 3px;
  transform: rotate(-3deg);
}

.showcase-title {
  padding: 0 0 3px 0.35em;
  font-family: var(--zs-font-serif);
  font-size: 20px;
  font-weight: 700;
  color: #144080;
  letter-spacing: 0.35em;
  border-bottom: 3px double #1b56a8;
}

.showcase-date {
  font-size: 12px;
  font-weight: 600;
  color: #1b56a8;
}

.showcase-table {
  border: 1.5px solid #1b56a8;
}

.showcase-row {
  display: grid;
  grid-template-columns: 1.7fr 0.7fr 0.85fr;
  gap: 8px;
  align-items: center;
  padding: 7px 10px;
  font-size: 12.5px;
  border-bottom: 1px solid #467bc2;

  &:last-child {
    border-bottom: none;
  }

  span:nth-child(2),
  span:nth-child(3) {
    text-align: right;
  }
}

.showcase-row-head {
  font-weight: 700;
  color: #144080;
  background-color: #f6e8a6;
}

.showcase-row-foot {
  font-weight: 700;
  color: #144080;
  background-color: #f6e8a6;
}

.showcase-num {
  font-family: var(--zs-font-num);
  font-weight: 700;
  font-variant-numeric: tabular-nums;
}

.showcase-total {
  font-family: var(--zs-font-num);
  font-size: 14px;
  font-weight: 700;
  font-variant-numeric: tabular-nums;
  color: #c62828;
}

.brand-pillars {
  display: flex;
  flex-direction: column;
  gap: 10px;
  padding: 0;
  margin: 0;
  font-size: 13.5px;
  color: #cfe0d8;

  li {
    display: flex;
    gap: 10px;
    align-items: center;
  }
}

.pillar-dot {
  flex-shrink: 0;
  width: 6px;
  height: 6px;
  background-color: #e9c46a;
  border-radius: 50%;
}

/* 右侧：纯净纸面登录区 */
.login-form-pane {
  position: relative;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  padding: 28px 24px;
}

.form-pane-top {
  position: absolute;
  top: 20px;
  right: 24px;
}

.login-theme-btn {
  display: inline-flex;
  gap: 6px;
  align-items: center;
  height: 32px;
  padding: 0 12px;
  font-size: 13px;
  font-weight: 500;
  color: var(--zs-ink-secondary);
  cursor: pointer;
  background-color: var(--zs-surface);
  border: 1px solid var(--zs-border);
  border-radius: 999px;
  transition: border-color 0.16s ease, color 0.16s ease;

  &:hover {
    color: var(--zs-brand);
    border-color: var(--zs-brand-border);
  }
}

.login-card-wrap {
  width: 100%;
  max-width: 420px;
}

.mobile-brand {
  display: none;
  gap: 12px;
  align-items: center;
  justify-content: center;
  margin-bottom: 22px;
}

.mobile-logo-badge {
  display: inline-flex;
  flex-shrink: 0;
  align-items: center;
  justify-content: center;
  width: 44px;
  height: 44px;
  background-color: var(--zs-surface);
  border: 1px solid var(--zs-border);
  border-radius: 11px;
  box-shadow: var(--zs-shadow-card);
}

.mobile-logo-img {
  display: block;
  width: 32px;
  height: 32px;
  object-fit: contain;
}

.mobile-title {
  font-size: 20px;
  font-weight: 800;
  color: var(--zs-ink);
}

.mobile-sub {
  font-size: 12px;
  color: var(--zs-ink-muted);
}

.login-card {
  overflow: hidden;
  background-color: var(--zs-surface);
  border: 1px solid var(--zs-border);
  border-radius: 12px;
  box-shadow: 0 14px 36px rgb(20 32 46 / 7%);
}

.login-card-accent {
  height: 4px;
  background: linear-gradient(90deg, #18342b 0%, #168053 58%, #e9c46a 100%);
}

.login-card-inner {
  padding: 32px 32px 26px;
}

.login-heading {
  margin-bottom: 24px;

  h1 {
    margin: 0 0 6px;
    font-size: 24px;
    font-weight: 800;
    line-height: 1.25;
    color: var(--zs-ink);
  }

  p {
    margin: 0;
    font-size: 13.5px;
    color: var(--zs-ink-muted);
  }
}

.login-form {
  :deep(.el-form-item__label) {
    padding-bottom: 6px;
    font-size: 13.5px;
    font-weight: 600;
    color: var(--zs-ink-secondary);
  }

  :deep(.el-form-item) {
    margin-bottom: 20px;
  }

  .submit-item {
    margin-top: 26px;
    margin-bottom: 0;
  }
}

.login-btn {
  width: 100%;
  height: 44px;
  font-size: 15px;
  font-weight: 700;
  letter-spacing: 0.06em;
  background-color: #18342b;
  border-color: #18342b;
  border-radius: 8px;

  &:hover,
  &:focus-visible {
    background-color: #214539;
    border-color: #214539;
  }
}

:global(html.dark) .login-btn {
  background-color: #168053;
  border-color: #168053;

  &:hover,
  &:focus-visible {
    background-color: #1d9a65;
    border-color: #1d9a65;
  }
}

.login-foot {
  margin-top: 20px;
  font-size: 12px;
  color: var(--zs-ink-muted);
  text-align: center;
}

@media (width <= 960px) {
  .login-shell {
    grid-template-columns: 1fr;
  }

  .login-brand-pane {
    display: none;
  }

  .mobile-brand {
    display: flex;
  }
}
</style>
