%global debug_package %{nil}
%global __os_install_post %{nil}
%global _build_id_links none

Name:           zhengshi-wms
Version:        %{?_app_version}%{!?_app_version:1.0.0}
Release:        1%{?dist}
Summary:        正时 WMS Linux 原生桌面客户端（.NET 10 + Avalonia + SkiaSharp + CUPS）
License:        Proprietary
URL:            https://wmsx.api.goexc.cn:1443

Requires:       fontconfig
Requires:       libICE
Requires:       libSM
Requires:       libX11
Requires:       libXi
Requires:       libXrandr
Requires:       libXcursor
Requires:       libglvnd-egl
Requires:       mesa-libGL
Requires:       libicu
Requires:       libwayland-client
Requires:       xdg-utils
Recommends:     cups-client
Recommends:     libsecret
Recommends:     google-noto-sans-cjk-vf-fonts

AutoReqProv:    no

%description
正时 WMS Linux 原生桌面客户端，面向 AlmaLinux 10 / RHEL 10 桌面环境，
支持 Wayland 原生与 XWayland 双后端、SkiaSharp A5R (210x148mm) 精确送货单打印、
CUPS 直打、Excel 报表导出与单实例托盘常驻。

%install
rm -rf %{buildroot}
install -d -m 0755 %{buildroot}/opt/zhengshi-wms
install -d -m 0755 %{buildroot}/usr/bin
install -d -m 0755 %{buildroot}/usr/share/applications
install -d -m 0755 %{buildroot}/usr/share/icons/hicolor/256x256/apps

cp -a %{_publish_dir}/. %{buildroot}/opt/zhengshi-wms/
chmod 0755 %{buildroot}/opt/zhengshi-wms/zhengshi-wms

ln -s /opt/zhengshi-wms/zhengshi-wms %{buildroot}/usr/bin/zhengshi-wms
install -m 0644 %{_desktop_file} %{buildroot}/usr/share/applications/zhengshi-wms.desktop
if [ -f "%{_icon_file}" ]; then
  install -m 0644 "%{_icon_file}" %{buildroot}/usr/share/icons/hicolor/256x256/apps/zhengshi-wms.png
fi

%files
/opt/zhengshi-wms
/usr/bin/zhengshi-wms
/usr/share/applications/zhengshi-wms.desktop
/usr/share/icons/hicolor/256x256/apps/zhengshi-wms.png

%post
if command -v update-desktop-database >/dev/null 2>&1; then
  update-desktop-database -q /usr/share/applications || true
fi
if command -v gtk-update-icon-cache >/dev/null 2>&1; then
  gtk-update-icon-cache -q /usr/share/icons/hicolor || true
fi

%postun
if command -v update-desktop-database >/dev/null 2>&1; then
  update-desktop-database -q /usr/share/applications || true
fi

%changelog
* Thu Dec 31 2026 Zhengshi WMS Team <dev@zhengshi.local> - 1.0.0-1
- Phase 5 full feature parity release (v1.0.0): materials, customer first-delivery & quotes, purchase/production plans, image library, and full ACL/system config (users, roles, menus, APIs, departments, operating entities, client app versions) — all 25 routes implemented with zero placeholder pages
* Thu Dec 31 2026 Zhengshi WMS Team <dev@zhengshi.local> - 0.5.0-1
- Phase 4 business partners (customer/supplier/carrier archives, balances & idempotent financial ledgers) and finance suite (acceptances redeem/reverse/void, sales/supplier invoices, sales & purchase invoice gap reconciliation with Excel export)
* Thu Dec 31 2026 Zhengshi WMS Team <dev@zhengshi.local> - 0.4.0-1
- Phase 3 inbound full lifecycle (quick/fast inbound, finance approve/reject, revise, correct, lock/unlock, legacy records, safe remove) and inbound report (supplier/customer sides, Excel export, A4 landscape print)
* Thu Dec 31 2026 Zhengshi WMS Team <dev@zhengshi.local> - 0.3.0-1
- Phase 2 outbound finance loop (approve/reject, revise, correct, lock/unlock, safe remove preview) and outbound report (ByMaterial/ByOrder, ClosedXML export, SkiaSharp A4 landscape print)
* Thu Dec 31 2026 Zhengshi WMS Team <dev@zhengshi.local> - 0.2.0-1
- Phase 1 login, dynamic sidebar, home workspace, outbound vouchers, fast dispatch, confirm receipt and fast receipt
* Thu Dec 31 2026 Zhengshi WMS Team <dev@zhengshi.local> - 0.1.0-1
- Phase 0 initial AlmaLinux 10 package (.NET 10 + Avalonia 12 + SkiaSharp + CUPS)
