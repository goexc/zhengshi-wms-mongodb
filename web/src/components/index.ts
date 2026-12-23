import { App } from "vue";
//对外暴露插件对象

import SvgIcon from "@/components/SvgIcon/index.vue";
import Pagination from "@/components/Pagination/index.vue";
import PermsButton from "@/components/PermsButton/index.vue";
import PermsLink from "@/components/PermsLink/index.vue";
import ImageUpload from "@/components/ImageUpload/index.vue";
import MaterialCategoryListItem from "@/components/MaterialCategory/MaterialCategoryListItem.vue";
import SupplierPageItem from "@/components/Supplier/SupplierPageItem.vue";
import SupplierListItem from "@/components/Supplier/SupplierListItem.vue";
import CarrierPageItem from "@/components/Carrier/CarrierPageItem.vue";

const allGlobalComponent: any = {
  SvgIcon,
  Pagination,
  PermsButton,
  PermsLink,
  ImageUpload,
  MaterialCategoryListItem,
  SupplierPageItem,
  SupplierListItem,
  CarrierPageItem,
};
export default {
  //install方法
  install(app: App) {
    Object.keys(allGlobalComponent).forEach((key) => {
      //注册为全局组件
      app.component(key, allGlobalComponent[key]);
    });
  },
};
