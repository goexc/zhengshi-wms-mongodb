import type { App, Component } from "vue";
import SvgIcon from "@/components/SvgIcon/index.vue";
import Pagination from "@/components/Pagination/index.vue";
import PermsButton from "@/components/PermsButton/index.vue";
import PermsLink from "@/components/PermsLink/index.vue";
import ImageUpload from "@/components/ImageUpload/index.vue";
import MaterialCategoryListItem from "@/components/MaterialCategory/MaterialCategoryListItem.vue";
import SupplierPageItem from "@/components/Supplier/SupplierPageItem.vue";
import SupplierListItem from "@/components/Supplier/SupplierListItem.vue";
import CarrierPageItem from "@/components/Carrier/CarrierPageItem.vue";
import OperatingEntitySelect from "@/components/OperatingEntity/OperatingEntitySelect.vue";
import MoneyText from "@/components/Common/MoneyText.vue";
import QuantityInput from "@/components/Common/QuantityInput.vue";
import VoucherStamp from "@/components/Common/VoucherStamp.vue";
import ListPage from "@/components/PageShell/ListPage.vue";

const allGlobalComponent: Record<string, Component> = {
  SvgIcon,
  Pagination,
  PermsButton,
  PermsLink,
  ImageUpload,
  MaterialCategoryListItem,
  SupplierPageItem,
  SupplierListItem,
  CarrierPageItem,
  OperatingEntitySelect,
  MoneyText,
  QuantityInput,
  VoucherStamp,
  ListPage,
};

export default {
  install(app: App) {
    Object.keys(allGlobalComponent).forEach((key) => {
      app.component(key, allGlobalComponent[key]);
    });
  },
};
