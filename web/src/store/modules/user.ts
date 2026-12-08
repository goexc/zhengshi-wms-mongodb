import { defineStore } from "pinia";
import piniaPersistConfig from "@/config/piniaPersist";
import type { Account } from "@/api/user/types.ts";

export const useUserStore = defineStore("zs-user", {
  state: (): { account: Account; token: string } => ({
    token: "",
    account: <Account>{},
  }),
  getters: {},
  actions: {
    // Set Token
    setToken(token: string) {
      this.token = token;
    },
    // Set setUserInfo
    setAccount(account: Account) {
      this.account = account;
    },
    clearSession() {
      this.token = "";
      this.account = <Account>{};
    },
  },
  persist: piniaPersistConfig("zs-user"),
});
