# Danh sách Phương tiện Ứng viên cho 8 Phe Hải quân (SeaCombat Simulator)

> **Mục đích:** Tổng hợp toàn bộ các lớp tàu mặt nước, tàu ngầm, UUV/USV và khí tài không quân hải quân (~2015–2035) cho **8 nước / khối hải quân** để rà soát, tinh gọn và ánh xạ trực tiếp sang `platforms.json` của `SeaCombat.SimCore`.  
> **Quy ước IP (An toàn pháp lý):** Cột **"Mã dùng trong Game"** chỉ dùng mã định danh quân sự/chương trình nhà nước hoặc mã vai trò trung tính — **không dùng tên thương mại/nhà thầu**. Cột **"Tham chiếu OSINT"** chỉ dùng để đối chiếu kỹ thuật nội bộ.  
> **Liên kết vũ khí:** Mọi mã trong cột **"Vũ khí tương thích"** khớp trực tiếp với [CANDIDATE_WEAPONS_8_FACTIONS.md](CANDIDATE_WEAPONS_8_FACTIONS.md).

---

## 1. Quy chuẩn 13 Nhóm Phương tiện trên 3 Domain Playable

| Domain | Mã nhóm | Tên nhóm | Vai trò lõi trong Simulator |
| :--- | :--- | :--- | :--- |
| **Surface** | **S1** | **USV / Fast Attack** | Xuồng không người lái vũ trang & tàu tấn công tên lửa cỡ nhỏ tốc độ cao, khó bắt radar. |
| **Surface** | **S2** | **Corvette / Light Frigate** | Tác chiến ven bờ, hộ tống nhẹ, chống USV/UAV & phóng loạt tên lửa du kích. |
| **Surface** | **S3** | **Multi-Role / ASW Frigate** | Xương sống săn ngầm (sonar kéo + trực thăng) & hộ tống phòng không tầm trung. |
| **Surface** | **S4** | **Destroyer / Large DDG** | Trung tâm phòng không/BMD hạm đội — radar mảng pha 4 mặt, `64–144` VLS, dẫn bắn CEC. |
| **Surface** | **S5** | **LHD / Drone Carrier / Light CV** | Tàu đổ bộ/tàu sân bay hạng nhẹ chở trực thăng, bầy đàn UCAV/UAV hoặc tiêm kích STOVL. |
| **Surface** | **S6** | **Fleet Carrier (CVN / CV)** | Siêu tàu sân bay chủ lực chiếu sức mạnh không quân hạm (tiêm kích + AEW&C + EW). |
| **Subsurface** | **U1** | **SSK (AIP / Li-ion)** | Tàu ngầm điện–diesel cải tiến, cực êm ở vùng nước nông/eo biển — sát thủ phục kích. |
| **Subsurface** | **U2** | **SSN (Attack / VLS)** | Tàu ngầm hạt nhân tấn công đa năng, tốc độ cao, hành trình dài & mang VLS. |
| **Subsurface** | **U3** | **UUV / XLUUV** | Thiết bị lặn không người lái trinh sát ngầm, thả mồi bẫy/thủy lôi thông minh. |
| **Air** | **A1** | **Naval Helicopter** | Trực thăng hạm ASW (sonar nhúng + phao thủy âm), ASuW chống USV, hoặc AEW heli. |
| **Air** | **A2** | **Maritime UAV / Deck UCAV** | Trinh sát ISR mở rộng đường chân trời radar/CEC, tiếp dầu/mồi nhử, hoặc tấn công tàng hình. |
| **Air** | **A3** | **Naval Fighter** | Tiêm kích hạm đa năng / tàng hình giành ưu thế trên không & phóng AShM/ARM tầm xa. |
| **Air** | **A4** | **Carrier AEW&C & EW** | Cảnh báo sớm đường không & chế áp điện tử phá lưới radar AESA đối phương. |

> *Ghi chú:* Máy bay tuần tra biển căn cứ bờ (**MPA**) mặc định nằm ở nhóm chi viện **Coastal Support (`G9`)** để tránh bắt người chơi quản lý sân bay đất liền. Một số máy bay tiêm kích/AEW căn cứ bờ (của Nhật, Hàn, Nga) được ghi chú rõ là *tùy chọn bờ* nếu muốn đưa vào trận.

**Các trường chính trong `platforms.json` mà mỗi dòng gợi ý:**
`vls_cells` (số ống VLS hoặc bệ phóng cố định), `rcs_tier` (`Ultra-Low` / `Low` / `Medium` / `High` / `Massive`), `acoustic_tier` (`Silent` / `Very Quiet` / `Quiet` / `Moderate` / `Noisy`), `sensors_cec` (radar mảng pha / sonar kéo / cờ `has_cec`), `hangar_capacity` (số trực thăng/UAV/máy bay), `compatible_weapons`.

---

## 2. Danh sách Ứng viên chi tiết theo 8 Phe

### Phe 1 — Đại Bàng Đầu Trắng (Mỹ)
*Cấu trúc hạm đội:* Siêu mạnh viễn dương, đồng bộ CEC 100%, không quân hạm/EW áp đảo. *Khoảng trống:* Không có SSK AIP.

| Nhóm | Mã dùng trong Game (An toàn IP) | Thông số mô phỏng (Cỡ / VLS / Cảm biến / Hangar) | Vũ khí tương thích | Tham chiếu OSINT *(nội bộ)* |
| :--- | :--- | :--- | :--- | :--- |
| S1 | `USV-L / M` | ~500–2,000 t / `0–32` VLS mô-đun / RCS Low / `CEC` mở rộng | `RGM-174`, `RGM-109E MST`, `USV-M` | Medium/Large USV program |
| S2 | `LCS-2 Mod` | ~3,100 t / `0` VLS (bệ phóng rời) / Tốc độ cao (~40 kt) / Hangar: 2 heli hoặc UAV | `RGM-184A`, `Mk 110 (57mm)`, `Mk 38`, `AGM-114/179` | Independence-class LCS *(nâng cấp NSM)* |
| S3 | `FFG-62` | ~7,300 t / `32` VLS / Radar AESA + sonar kéo / `CEC` / Hangar: 1 heli + UAV | `RIM-66M`, `RIM-162 Block 2`, `RGM-184A`, `Mk 110`, `Mk 54` | Constellation-class FFG |
| S4 | `DDG-51 Flt III` | ~9,700 t / `96` VLS / Dual-band AESA `AN/SPY-6` / `CEC` / Hangar: 2 heli | `RIM-161`, `RIM-174`, `RIM-66M`, `RIM-162 Block 2`, `RUM-139C`, `Mk 5 HEL`, `AN/SLQ-32(V)7` | Arleigh Burke Flight III |
| S4 | `DDG-1000` | ~15,600 t / `80` VLS lớn + khoang CPS / RCS **Ultra-Low** / `CEC` / Hangar: 2 heli | `CPS-HGB`, `RGM-109E MST`, `RIM-162 Block 2`, `Mk 38` | Zumwalt-class *(cấu hình CPS)* |
| S4 | `DDG(X)` | *Cận tương lai:* ~13,500 t / `96` VLS (đổi sang 12 CPS) / AESA lớn + nguồn Laser mạnh | `CPS-HGB`, `RIM-174`, `RIM-161`, `Mk 5 HEL` (150kW+) | DDG(X) concept |
| S5 | `LHA-8` | ~45,000 t / Tự vệ RAM+CIWS / `CEC` / Hangar: **~16–20 `F-35B` hoặc heli/UAV** | `RIM-116 Block 2B`, `RIM-162`, `Mk 15 Mod 25`, `Mk 38` | America-class Flight I |
| S6 | `CVN-78` | ~100,000 t / Hạt nhân / EMALS / RCS Massive / Hangar: **~75+ máy bay** | `RIM-116 Block 2B`, `RIM-162 Block 2`, `Mk 15 Mod 25`, `AN/SLQ-32(V)7` | Gerald R. Ford-class |
| U1 | *(Không có)* | *Mỹ không biên chế tàu ngầm SSK AIP — tạo điểm yếu rõ ở eo biển nông* | — | — |
| U2 | `SSN-774 Blk V` | ~10,200 t / Hạt nhân / **40 ống VLS** (Payload Module) + 4 ống 533mm / Quiet | `Mk 48 Mod 7`, `RGM-109E MST`, `CPS-HGB` *(tương lai)*, `Mk 67` | Virginia-class Block V |
| U2 | `SSN-21` | ~9,100 t / Hạt nhân / 8 ống 660mm, tải đạn cực lớn / **Very Quiet**, săn ngầm đỉnh | `Mk 48 Mod 7`, `Mk 67 Smart Mine` | Seawolf-class |
| U3 | `XLUUV-US` | Lặn tự hành cỡ lớn / Tầm rất xa / Thả thủy lôi, trinh sát & mồi bẫy âm thanh | `Mk 67 Smart Mine`, `AN/SLQ-25E` *(biến thể mồi)* | Orca XLUUV |
| A1 | `MH-60R` | Trực thăng ASW/ASuW / Sonar nhúng + phao thủy âm + datalink `CEC` | `Mk 54 Mod 1`, `AGM-114 / 179` | MH-60R Seahawk |
| A2 | `MQ-9B Sea` | UAV ISR biển tầm xa / Radar mặt biển + phao thủy âm + `CEC` relay | `Mk 54 Mod 1`, `OWA-UAV-US` *(nhiệm vụ trinh sát)* | MQ-9B SeaGuardian |
| A2 | `MQ-25` | UAV tiếp dầu & trinh sát trên CVN / Tăng tầm tác chiến tiêm kích hạm | *(Hỗ trợ — không mang đạn chính)* | MQ-25 Stingray |
| A3 | `F-35C` | Tiêm kích hạm **tàng hình (RCS Ultra-Low)** / Cảm biến tổng hợp + `CEC` | `AIM-120D / AIM-260`, `AIM-9X`, `AGM-158C`, `AGM-88G` | F-35C Lightning II |
| A3 | `F-35B` | Tiêm kích STOVL tàng hình triển khai từ `LHA-8` / `CEC` | `AIM-120D`, `AIM-9X`, `AGM-158C` *(ngoài)* / `AGM-184J` | F-35B Lightning II |
| A3 | `F/A-18E/F Blk III` | Tiêm kích hạm đa năng tải trọng nặng / `CEC` / Căn cứ CVN | `AIM-174B`, `AIM-120D`, `AIM-9X`, `AGM-158C`, `AGM-88G` | Super Hornet Block III |
| A4 | `E-2D` | **AEW&C hạm đội** / Radar UHF phát hiện mục tiêu tàng hình & tên lửa bám biển / `CEC` | *(Cảm biến mạng — giá trị Marginal Impact rất cao)* | E-2D Advanced Hawkeye |
| A4 | `EA-18G` | **Máy bay tác chiến điện tử (EW)** / Gây nhiễu tầm xa phá lưới AESA + diệt radar | `AGM-88G`, `AIM-120D` | EA-18G Growler |

---

### Phe 2 — Rồng (Trung Quốc)
*Cấu trúc hạm đội:* VLS cỡ lớn dày đặc, đầy đủ cả SSK AIP lẫn SSN, tàu đổ bộ phóng drone EMALS & không quân hạm đang hoàn thiện.

| Nhóm | Mã dùng trong Game (An toàn IP) | Thông số mô phỏng (Cỡ / VLS / Cảm biến / Hangar) | Vũ khí tương thích | Tham chiếu OSINT *(nội bộ)* |
| :--- | :--- | :--- | :--- | :--- |
| S1 | `USV-CN Armed` | ~100–500 t / Bầy đàn ven bờ / RCS Low / Gắn tên lửa nhẹ hoặc drone | `YJ-9 / KD-10`, `OWA-UAV-CN`, `H/PJ-17` | Unmanned combat boat |
| S1 | `Type 022` | ~220 t / Hai thân xuyên sóng **50+ kt** / RCS Low / 8 ống AShM | `YJ-83J`, `AK-630` *(tương đương)* | Type 022 Houbei |
| S2 | `Type 056A` | ~1,500 t / `0` VLS (4 ống AShM) / Sonar kéo ASW vùng nông / Bãi đáp heli | `YJ-83J`, `HHQ-10`, `H/PJ-26`, `Yu-7 / 11` | Type 056A Jiangdao |
| S3 | `Type 054B` | ~5,500–6,000 t / `32` VLS / Radar AESA mới + sonar kéo / Hangar: 1–2 heli | `HHQ-16C/FE`, `YJ-83J`, `Yu-8`, `HHQ-10`, `H/PJ-11` | Type 054B frigate |
| S4 | `Type 052DL` | ~7,500 t / `64` VLS cỡ lớn (850mm) / AESA 4 mặt + radar cảnh báo sớm mét | `HHQ-9B/C`, `YJ-18`, `CJ-10`, `Yu-8`, `H/PJ-11`, `HHQ-10` | Type 052DL Luyang III |
| S4 | `Type 055` | ~13,000 t / **`112` VLS cỡ lớn (850mm)** / Dual-band AESA / Hangar: 2 heli | `HHQ-9B/C`, `HQ-26`, `YJ-18`, `YJ-21`, `FM-3000N`, `Yu-8`, `LW-30N HEL` | Type 055 Renhai |
| S5 | `Type 076` | ~40,000+ t / **EMALS phóng UCAV/UAV tàng hình** / Hangar lớn drone + heli | `HHQ-10`, `H/PJ-11`, `OWA-UAV-CN`, `GJ-11N` | Type 076 Drone LHD |
| S6 | `Type 003` | ~80,000+ t / Quy ước **3 EMALS** / RCS Massive / Hangar: ~60+ máy bay | `HHQ-10`, `H/PJ-11`, `Type 726-4` | Fujian-class CV |
| U1 | `Type 039C` | ~3,600 t / **AIP cực êm**, tháp chỉ huy tàng hình / 6 ống 533mm | `Yu-6 / 10`, `YJ-18` *(phóng ống)*, `EM-52 / 56` | Type 039C Yuan-class |
| U2 | `Type 093B / 095` | ~7,000–9,000 t / Hạt nhân / **12–18+ VLS** + 6 ống 533mm / Quiet *(095)* | `Yu-6 / 10`, `YJ-18`, `YJ-21` *(095 ứng viên)*, `EM-52 / 56` | Shang-III / Type 095 |
| U3 | `HSU-001` | UUV cỡ lớn / Trinh sát đáy biển & rải thủy lôi/cảm biến | `EM-52 / 56` *(tương đương mini)* | HSU-001 XLUUV |
| A1 | `Z-20F` | Trực thăng ASW mới / Sonar nhúng + phao thủy âm + datalink | `Yu-7 / 11`, `YJ-9 / KD-10` | Z-20F naval heli |
| A2 | `GJ-11N` | **UCAV tàng hình cánh bay** phóng từ `Type 076` / `Type 003` | `OWA-UAV-CN`, `YJ-9 / KD-10`, `YJ-91 / LD-10` | GJ-11 navalized |
| A2 | `WZ-7 / BZK-005` | UAV trinh sát biển tầm cao–dài giờ / Mở track mặt nước cho `YJ-21` | *(Trinh sát / chỉ thị mục tiêu)* | WZ-7 / BZK-005 |
| A3 | `J-35` | Tiêm kích hạm **tàng hình (RCS Ultra-Low)** triển khai từ `Type 003` | `PL-15`, `PL-10`, `YJ-91 / LD-10` | J-35 naval stealth |
| A3 | `J-15T` | Tiêm kích hạm hạng nặng (phóng máy phóng) / Tải trọng lớn | `PL-17`, `PL-15`, `PL-10`, `YJ-12 / 21K` | J-15T Flanker |
| A4 | `KJ-600` | **AEW&C hạm đội** trên `Type 003` / Bắt mục tiêu bay thấp & tàng hình | *(Cảm biến mạng)* | KJ-600 |
| A4 | `J-15D` | **Máy bay EW chuyên dụng** gây nhiễu phá lưới AESA + mang ARM | `YJ-91 / LD-10`, `PL-15` | J-15D EW |

---

### Phe 3 — Gấu Trắng (Nga)
*Cấu trúc hạm đội:* Tàu nhỏ nhưng nhét tên lửa quá cỡ/siêu vượt âm, hạm đội tàu ngầm (SSN/SSGN/SSK) rất đáng gờm. *Khoảng trống:* Không có CVN hiện đại ổn định, thiếu AEW&C cánh bằng.

| Nhóm | Mã dùng trong Game (An toàn IP) | Thông số mô phỏng (Cỡ / VLS / Cảm biến / Hangar) | Vũ khí tương thích | Tham chiếu OSINT *(nội bộ)* |
| :--- | :--- | :--- | :--- | :--- |
| S1 | `Project 22800` | **~800 t nhưng mang `8` UKSK VLS!** / RCS Low / Giá rẻ đánh du kích | `3M54`, `3M55`, `3M22` *(nâng cấp)*, `3M89M CIWS`, `AK-176MA` | Karakurt-class |
| S1 | `USV-RU` | Xuồng cảm tử/tấn công ven bờ *(cận tương lai)* | `OWA-UAV-RU` *(biến thể đầu đạn)* | Unmanned strike boat |
| S2 | `Project 20380 / 20385` | ~2,200–2,500 t / **`8` UKSK + `16` Redut VLS** / Sonar kéo / Hangar: 1 heli | `3M54`, `3M22`, `9M96E/E2`, `9M100`, `M-15`, `A-190` | Steregushchiy / Gremyashchiy |
| S3 | `Project 22350 / 22350M` | ~5,400 t (*M:* ~7,000 t) / **`16–48` UKSK + `32–48` Redut VLS** / AESA 4 mặt | `3M22`, `3M55`, `3M54`, `9M96E2`, `9M100`, `91RT2`, `M-15`, `A-192M` | Admiral Gorshkov / 22350M |
| S4 | `Project 11442M` | **~25,800 t / `80` UKSK VLS + `96` SAM tầm xa** / Hạt nhân / Hangar: 3 heli | `3M22`, `3M55`, `3M14`, `48N6DM / 40N6M`, `3M89M CIWS`, `91RT2` | Admiral Nakhimov upgrade |
| S4 | `Project 1155M` | ~7,500 t / Nâng cấp `16` UKSK + ASW nặng / Giữ vai trò hộ tống săn ngầm | `3M54`, `3M24U`, `91RT2`, `MTT/MPT-1`, `AK-630M` | Marshal Shaposhnikov mod |
| S5 | `Project 23900` | ~40,000 t *(cận tương lai)* / LHD chở **16+ trực thăng** + UAV | `3M89M CIWS`, `A-190`, `OWA-UAV-RU` | Ivan Rogov-class LHD |
| S6 | *(Không có)* | *Không đưa CVN cũ vào vòng chuẩn để giữ bản sắc "Sát thủ tàu ngầm + Tên lửa"* | — | — |
| U1 | `Project 636.3 / 677` | ~3,100–3,900 t / Điện–diesel **cực êm** (*677* ứng viên AIP) / 6 ống 533mm | `UGST`, `VA-111`, `3M54` *(636.3)*, `MG-74` | Improved Kilo / Lada |
| U2 | `Project 885M` | ~13,800 t / Hạt nhân / **`32` UKSK VLS** + 10 ống 533mm / **Very Quiet** | `3M22`, `3M55`, `3M54`, `3M14`, `UGST`, `VA-111`, `MG-74` | Yasen-M (SSGN/SSN) |
| U3 | `UUV-RU Deep` | Thiết bị lặn không người lái trinh sát/rải mồi tầm sâu | *(Trinh sát & mồi bẫy âm thanh)* | Harpsichord-2R class |
| A1 | `Ka-27M` | Trực thăng ASW / Radar 360° + sonar nhúng + phao thủy âm | `MTT / MPT-1` | Ka-27M Helix |
| A1 | `Ka-52K` | Trực thăng tấn công trên `Project 23900` / Chuyên diệt USV & tàu nhẹ | `Izdeliye 305`, `Kh-35U` | Ka-52K Katran |
| A1 | `Ka-31` | **Trực thăng AEW** (radar quay dưới bụng) / Tầm thấp hơn máy bay cánh bằng | *(Cảm biến mạng)* | Ka-31 Helix-B |
| A2 | `UAV-RU Maritime` | UAV trinh sát biển / Cảm tử bầy đàn | `OWA-UAV-RU` | Orlan/Orion navalized |
| A3 | `MiG-29KR` *(tùy chọn bờ)* | Tiêm kích hải quân đa năng / Mang AShM & ARM | `R-77M`, `R-74M`, `Kh-31PD`, `Kh-35U` | MiG-29KR |
| A4 | *(AEW heli `Ka-31`)* | *Thiếu AEW&C cánh bằng và máy bay EW hạm đội chuyên dụng* | — | — |

---

### Phe 4 — Sư Tử (Bắc Âu / Biển Bắc: Anh – Đức – Hà Lan – Thụy Điển – Na Uy)
*Cấu trúc hạm đội:* Vua chống ngầm (ASW), tàu tàng hình ven bờ & SSK AIP êm nhất thế giới. *Khoảng trống:* Mật độ VLS mỗi tàu thấp hơn Mỹ/Trung/Hàn.

| Nhóm | Mã dùng trong Game (An toàn IP) | Thông số mô phỏng (Cỡ / VLS / Cảm biến / Hangar) | Vũ khí tương thích | Tham chiếu OSINT *(nội bộ)* |
| :--- | :--- | :--- | :--- | :--- |
| S1 | `USV-North` | ~100–500 t / Trinh sát, rà phá thủy lôi & mang tên lửa nhẹ | `Light-AShM-Heli`, `30mm RWS` | Littoral USV |
| S1 | `YS-2000` | ~640 t / **RCS Ultra-Low (toàn thân carbon)** / Tác chiến eo biển | `Rb 15 Mk4`, `Mk 3 57mm`, `Tp 47`, `VL-MRSAM-26` *(MLU)* | Visby-class corvette |
| S2 | `Type 31 / K130 B2` | ~1,800–5,700 t / `0–32` VLS nhỏ / Tuần tra & hộ tống ven bờ | `RGM-184A` / `Rb 15 Mk4`, `VL-MRSAM-26`, `RIM-116`, `Mk 3 57mm` | Type 31 / Braunschweig B2 |
| S3 | `Type 26` | ~8,000 t / `24` Mk 41 + **`48` Sea Ceptor VLS** / **ASW đỉnh cao** (vỏ cách âm) / Hangar: 2 heli | `VL-MRSAM-26`, `RGM-184A` / `FC/ASW`, `324mm LWT-EU`, `Mk 45`, `Mk 15` | Type 26 City-class |
| S3 | `F126` | ~10,500 t / `16` Mk 41 (**64 Quad-pack**) / Đa năng viễn dương / Hangar: 2 heli | `RIM-162 Block 2`, `RGM-184A`, `RIM-116`, `127/64 LW`, `HEL-UK` *(tuỳ chọn)* | F126 Niedersachsen |
| S4 | `Type 45` | ~8,500 t / `48` Sylver + `24` CAMM (nâng cấp) / Radar phòng không tầm xa | `LR-SAM-45`, `VL-MRSAM-26`, `RGM-184A`, `HEL-UK 50kW` | Type 45 Daring-class |
| S4 | `F124 / LCF` | ~5,800–6,000 t / `32–40` Mk 41 VLS / AESA 4 mặt phòng không khu vực | `RIM-66M`, `RIM-162 Block 2`, `RGM-184A`, `127/64 LW`, `30mm-GK` | Sachsen / De Zeven Provinciën |
| S5 | `CVF-08` | ~65,000 t / STOVL (2 đảo chỉ huy) / Hangar: **~36–40 `F-35B` + heli** | `Mk 15`, `30mm RWS`, `MASS-EU` | Queen Elizabeth-class |
| U1 | `Type 212CD` | ~2,500 t / **AIP + vỏ tàng hình sonar (kim cương)** / **Silent** / 6 ống 533mm | `DM2A4`, `Smart Littoral Mine` | Type 212CD |
| U1 | `A26` | ~1,900 t / **AIP tối ưu vùng nông** + khoang thả UUV/người nhái | `Tp 47`, `533mm HWT-UK`, `Smart Littoral Mine` | Blekinge-class (A26) |
| U2 | `SSN-Astute` | ~7,400 t / Hạt nhân / 6 ống 533mm / **Very Quiet**, không có VLS riêng | `533mm HWT-UK`, `UGM-109E` | Astute-class |
| U3 | `XLUUV-EU` | Lặn tự hành cỡ lớn / Trinh sát đáy biển & rải thủy lôi | `Smart Littoral Mine` | XLUUV Europe |
| A1 | `AW101 ASW` | Trực thăng ASW hạng nặng / Sonar nhúng + tải ngư lôi lớn | `324mm LWT-EU`, `Light-AShM-Heli` | Merlin HM2 |
| A1 | `NH90 NFH / AW159` | Trực thăng hạm gọn nhẹ cho Frigate / ASW + diệt USV | `324mm LWT-EU`, `Light-AShM-Heli` | NH90 / Wildcat |
| A1 | `AW101-AEW` | **Trực thăng AEW** trên `CVF-08` (bù cho không có E-2D) | *(Cảm biến mạng)* | Merlin Crowsnest |
| A2 | `UAV-North ISR` | UAV trinh sát biển / Chuyển tiếp dữ liệu mục tiêu | *(Trinh sát)* | Maritime MALE/VTOL |
| A3 | `F-35B` | Tiêm kích STOVL tàng hình triển khai từ `CVF-08` | `BVRAAM-Ramjet`, `AIM-120D`, `WVR-IR-EU`, `AGM-184J` | F-35B (UK) |
| A4 | *(AEW heli `AW101-AEW`)* | *Không có AEW&C cánh bằng hay EW jet chuyên dụng* | — | — |

---

### Phe 5 — Bò Tót / Điểu Sư (Tây Âu – Địa Trung Hải: Pháp – Ý – Tây Ban Nha)
*Cấu trúc hạm đội:* Tàu tàng hình tinh gọn, phòng không BMD phản ứng nhanh, CIWS pháo dẫn đường 8 km, đủ cả CVN hạt nhân CATOBAR lẫn LHD F-35B.

| Nhóm | Mã dùng trong Game (An toàn IP) | Thông số mô phỏng (Cỡ / VLS / Cảm biến / Hangar) | Vũ khí tương thích | Tham chiếu OSINT *(nội bộ)* |
| :--- | :--- | :--- | :--- | :--- |
| S1 | `USV-Med` | ~100–400 t / Trinh sát & tấn công ven bờ Địa Trung Hải | `Light-AShM-Heli`, `20mm RWS-FR` | Unmanned combat boat |
| S2 | `EPC-Corvette` | ~3,000 t / `8–16` VLS nhỏ / Thiết kế mô-đun tàng hình mới | `MM40-B3C` / `AShM-IT Mk2E`, `VL-MSAM-FR`, `76/62 Guided-CIWS` | European Patrol Corvette |
| S3 | `FDI` | ~4,500 t / Mũi tàu ngược + **radar 4 mặt AESA số** / `16–32` VLS / Hangar: 1 heli | `SAM-30 B1NT`, `SAM-15 EC`, `MM40-B3C`, `MU90`, `76/62 SR`, `Broadband Acoustic Jammer` | FDI Belh@rra |
| S3 | `FREMM / FREMM-EVO` | ~6,000–6,700 t / `32` VLS / **ASW & Đa năng cân bằng** / Hangar: 2 heli | `MdCN-N`, `SAM-30 B1NT`, `AShM-IT Mk2E` / `MM40-B3C`, `127/64 LW`, `76/62 Guided-CIWS`, `MU90` | FREMM / FREMM-EVO |
| S3 | `F-110` | ~6,100 t / `16` Mk 41 (64 Quad-pack) / Radar mảng pha + ASW cao | `RIM-162 Block 2` *(chung chuẩn)*, `MM40-B3C`, `127/64 LW`, `324mm LWT` | Bonifaz-class F-110 |
| S4 | `Horizon-MLU / DDX-IT` | ~7,000–13,500 t / **`48–80` VLS** / Phòng không & BMD chủ lực / Hangar: 1–2 heli | `SAM-30 B1NT`, `SAM-15 EC`, `AShM-IT Mk2E`, `FC/ASW`, `127/64 LW`, `76/62 Guided-CIWS`, `ASROC-IT` | Horizon MLU / DDX Italy |
| S5 | `LHD-Trieste / LHD-61` | ~27,000–38,000 t / STOVL (cầu nhảy) / Hangar: **~12–16 `F-35B` hoặc heli** | `VL-MRSAM-IT`, `76/62 Guided-CIWS`, `40mm Rapid-CIWS` | Trieste / Juan Carlos I |
| S6 | `CVN-91 / PANG` | ~42,500 t (*PANG:* 75,000 t) / **Hạt nhân CATOBAR** / Hangar: ~40–60 máy bay | `SAM-15 EC`, `VL-MSAM-FR`, `HEL-FR 50kW`, `NGDS-EU` | Charles de Gaulle / PANG |
| U1 | `S-80 Plus / U212NFS` | ~1,600–3,000 t / **AIP cực êm** / 6 ống 533mm / Chuyên Địa Trung Hải | `533mm HWT-IT`, `DM2A4` *(chung chuẩn)*, `Sub Decoy` | S-80 Plus / U212NFS |
| U2 | `SSN-Suffren` | ~5,300 t / Hạt nhân gọn nhẹ / **Quiet**, không có VLS riêng | `F21`, `MM40-B3C` *(biến thể ngầm)*, `MdCN-N` | Suffren-class (Barracuda) |
| U3 | `UUV-Med` | Thiết bị lặn không người lái dò mìn & trinh sát ngầm | *(Trinh sát / mồi bẫy)* | Autonomous UUV |
| A1 | `NH90 NFH` | Trực thăng ASW/ASuW tiêu chuẩn FR–IT | `MU90`, `Light-AShM-Heli` | NH90 NFH |
| A1 | `H160M-N` | Trực thăng nhẹ đa năng / Chống USV, trinh sát | `Light-AShM-Heli` | H160M Guépard |
| A2 | `UCAV-N` | *Cận tương lai:* drone chiến đấu trên `CVN-91 / PANG` | `AAM-NG-FR`, `SCALP-N` *(biến thể nhỏ)* | Naval UCAV |
| A2 | `VSR700` | UAV trực thăng trên `FDI / FREMM` / Mở đường chân trời radar | *(Trinh sát)* | VSR700 |
| A3 | `Rafale M` | Tiêm kích hạm CATOBAR đa năng mạnh mẽ | `BVRAAM-Ramjet`, `AAM-NG-FR`, `AM39-B2M`, `SCALP-N` | Rafale M |
| A3 | `F-35B` | Tiêm kích STOVL tàng hình trên `LHD-Trieste / LHD-61` | `BVRAAM-Ramjet`, `AIM-120D` *(chung)*, `AGM-184J` | F-35B (IT) |
| A4 | `E-2D` | **AEW&C hạm đội** trên `CVN-91 / PANG` | *(Cảm biến mạng)* | E-2D (French Navy) |

---

### Phe 6 — Hạc Đầu Đỏ (Nhật Bản)
*Cấu trúc hạm đội:* Vua chống ngầm (ASW) & phòng thủ tên lửa (BMD), tàu ngầm pin Li-ion cực êm, khu trục cực lớn `ASEV`. *Khoảng trống:* Không có SSN và CVN lớn.

| Nhóm | Mã dùng trong Game (An toàn IP) | Thông số mô phỏng (Cỡ / VLS / Cảm biến / Hangar) | Vũ khí tương thích | Tham chiếu OSINT *(nội bộ)* |
| :--- | :--- | :--- | :--- | :--- |
| S1 | `USV-JP` | ~100–300 t / Trinh sát & rà phá thủy lôi mở rộng | `30mm RWS` *(tùy chọn)* | Modular USV |
| S2 | `FFM-1 / New FFM` | ~5,500–6,200 t / **RCS cực thấp**, tự động hóa cao / `16–32` VLS | `Type 17`, `Type 23 A-SAM`, `Type 07 VL-ASROC`, `RIM-116`, `Mk 45` | Mogami / New FFM |
| S3 | `DD-119` | ~6,800 t / `32` VLS / Chuyên gia ASW & hộ tống phòng không tầm trung | `RIM-162 Block 2`, `Type 07 VL-ASROC`, `Type 17`, `Type 12 LWT`, `Mk 15` | Asahi-class DD |
| S4 | `DDG-179` | ~10,250 t / **`96` VLS** / Radar AESA + BMD chủ lực / Hangar: 1–2 heli | `RIM-161`, `RIM-174`, `RIM-66M`, `RIM-162`, `Type 17`, `Type 07`, `Mk 45` | Maya-class DDG |
| S4 | `ASEV-2027` | *Cận tương lai:* ~14,000+ t / **`128` VLS** / `AN/SPY-7` + năng lượng dư gắn **Railgun** | `RIM-161`, `RIM-174`, `Type 12 Mod`, `HVGP-N`, `RGM-109E`, `Railgun-JP 40mm` | ASEV BMD ship |
| S5 | `DDH-183 Mod` | ~27,000 t / **Tàu sân bay hạng nhẹ STOVL** / Hangar: **~12–14 `F-35B` + heli** | `RIM-116 Block 2`, `Mk 15`, `NOLQ-3D EW` | Izumo-class mod |
| S6 | *(Không có)* | *Không có siêu tàu sân bay CATOBAR* | — | — |
| U1 | `SS-513` | ~4,200 t / **Pin Lithium-ion (hành trình tốc độ cao mà cực êm)** / 6 ống 533mm | `Type 18`, `Type 12 Mod` *(ứng viên ngầm)*, `FAJ / MOD Decoy` | Taigei-class SSK |
| U2 | *(Không có)* | *Nhật Bản không vận hành SSN* | — | — |
| U3 | `OZZ-5 UUV` | Thiết bị lặn không người lái dò mìn & cảnh báo ngầm | *(Trinh sát đáy biển)* | OZZ-5 UUV |
| A1 | `SH-60L` | Trực thăng ASW thế hệ mới / Sonar nhúng hiệu suất cao | `Type 12 LWT` | SH-60L Seahawk |
| A2 | `MQ-9B Sea-JP` | UAV ISR biển tầm xa / Mở track cho `Type 12 Mod` & `HVGP` | *(Trinh sát / chỉ thị)* | MQ-9B SeaGuardian |
| A3 | `F-35B` | Tiêm kích STOVL tàng hình triển khai từ `DDH-183 Mod` | `AAM-4B` *(hoặc `AIM-120D`)*, `JNAAM`, `AAM-5B`, `AGM-184J` | F-35B (JASDF) |
| A3 | `F-2 / F-X` *(tùy chọn bờ)* | Tiêm kích chống hạm tốc độ cao phóng từ sân bay bờ | `ASM-3A`, `JNAAM`, `AAM-5B` | F-2 / GCAP coastal |
| A4 | `E-2D-JP` *(tùy chọn bờ)* | Cảnh báo sớm đường không xuất phát từ bờ *(không đậu trên DDH)* | *(Cảm biến mạng)* | E-2D (JASDF) |

---

### Phe 7 — Hổ (Hàn Quốc)
*Cấu trúc hạm đội:* "Kho vũ khí nổi" mật độ VLS cực dày (`KVLS-II`), độc nhất vô nhị với **SSK AIP có 10 ống VLS**. *Khoảng trống:* Chưa có CVN hoàn chỉnh và SSN.

| Nhóm | Mã dùng trong Game (An toàn IP) | Thông số mô phỏng (Cỡ / VLS / Cảm biến / Hangar) | Vũ khí tương thích | Tham chiếu OSINT *(nội bộ)* |
| :--- | :--- | :--- | :--- | :--- |
| S1 | `USV-KR Combat` | ~100–300 t / Xuồng chiến đấu không người lái tốc độ cao | `2.75in Guided Rocket-KR` | Combat USV (ROKN) |
| S1 | `PKX-B` | ~230 t / Tàu tấn công nhanh 40 kt chuyên trị ven bờ | `2.75in Guided Rocket-KR`, `76/62`, `SSM-700K` *(nâng cấp)* | Chamsuri-II (PKMR) |
| S2 | `FFX-III` | ~4,300 t / **`16` KVLS** / Cột buồm tích hợp AESA 4 mặt / Hangar: 1 heli | `K-SAAM`, `K745A1`, `SSM-700K`, `K-SLCM-3`, `Mk 45`, `CIWS-II` | Chungnam-class (FFX-III) |
| S4 | `KDDX` | *Cận tương lai:* ~6,500–8,000 t / **`64+` KVLS-I/II** / Thân tàng hình điện hóa | `L-SAM-N`, `M-SAM-N`, `K-SAAM`, `K-AShM-Sup`, `CIWS-II`, `HEL-KR` | KDDX destroyer |
| S4 | `KDX-III B2` | ~10,000+ t / **`128` VLS (88 Mk 41 + 40 KVLS-I/II)!** / Dual-role BMD+Strike | `RIM-161`, `RIM-174`, `K-SAAM`, `K-SLCM-3`, `K-AShM-Sup`, `K745A1`, `CIWS-II` | Jeongjo the Great-class |
| S5 | `LPH-6111 Mod / CVX-Drone` | ~18,800–35,000 t / Đổ bộ chở trực thăng / nâng cấp **Drone Carrier** | `CIWS-II`, `RIM-116`, `LPH-UCAV` | Dokdo / CVX-Drone |
| S6 | *(Không có)* | *Chưa biên chế CVN lớn* | — | — |
| U1 | `KSS-III B2` | ~4,000 t / **AIP + Pin Li-ion + `10` ống VLS trên tàu ngầm điện–diesel!** | `K-SLBM-4`, `K-SLCM-3`, `K761`, `TACM` | Dosan Ahn Changho B2 |
| U2 | *(Không có)* | *Chưa biên chế SSN* | — | — |
| U3 | `UUV-KR` | Thiết bị lặn không người lái trinh sát/rải mồi | *(Trinh sát đáy biển)* | UUV program |
| A1 | `MH-60R-KR / AW159` | Trực thăng ASW/ASuW trên Frigate & DDG | `K745`, `2.75in Guided Rocket-KR` | MH-60R / Wildcat (ROKN) |
| A2 | `LPH-UCAV` | Drone tấn công/trinh sát triển khai từ tàu đổ bộ `LPH/CVX` | `K-AShM-Air` *(nhỏ)* / Trinh sát | Naval UCAV |
| A3 | `KF-21N` *(cận tương lai/bờ)* | Tiêm kích đa năng biển hóa (bờ hoặc tàu sân bay tương lai) | `BVRAAM-Ramjet`, `AIM-120D`, `WVR-IR-KR`, `K-AShM-Air` | KF-21N concept |
| A4 | `AEW-737` *(tùy chọn bờ)* | Cảnh báo sớm đường không xuất phát từ bờ | *(Cảm biến mạng)* | Peace Eye AEW&C |

---

### Phe 8 — Voi (Ấn Độ)
*Cấu trúc hạm đội:* Kho vũ khí lai Đông–Tây, dày đặc tên lửa siêu thanh Mach 3 (`PJ-10`) trên mọi cỡ tàu kể cả corvette, có tàu sân bay & kế hoạch SSN/DDG lớn.

| Nhóm | Mã dùng trong Game (An toàn IP) | Thông số mô phỏng (Cỡ / VLS / Cảm biến / Hangar) | Vũ khí tương thích | Tham chiếu OSINT *(nội bộ)* |
| :--- | :--- | :--- | :--- | :--- |
| S1 | `USV-IN` | ~100–300 t / Tuần tra & trinh sát ven bờ Ấn Độ Dương | `30mm RWS` *(tùy chọn)* | Autonomous boat |
| S2 | `NGMV` | *Cận tương lai:* ~1,500 t / **Corvette tàng hình mang `8` `PJ-10`!** | `PJ-10 / PJ-10 ER`, `VL-SRSAM-IN`, `AK-630M`, `76/62 SR` | Next-Gen Missile Vessel |
| S2 | `Project 28` | ~3,300 t / Chuyên gia **ASW vùng nông** (không có SAM tầm xa) | `TAL-324`, `RBU-6000`, `76/62 SR`, `AK-630M` | Kamorta-class corvette |
| S3 | `Project 17A` | ~6,670 t / `32` VLS + **`8` `PJ-10`** / Tàng hình cân bằng / Hangar: 2 heli | `LR-SAM-IN`, `PJ-10 / PJ-10 ER`, `TAL-324`, `76/62 SR`, `AK-630M` | Nilgiri-class frigate |
| S3 | `Project 11356M` | ~4,000 t / `24` VLS Nga + **`8` `PJ-10`** / Hangar: 1 heli | `9M317ME`, `PJ-10`, `3M54E`, `100mm A-190E`, `RBU-6000`, `AK-630M` | Talwar-class Batch III/IV |
| S4 | `Project 15B` | ~7,400 t / `32` LR-SAM + **`16` `PJ-10` siêu thanh!** / AESA 4 mặt / Hangar: 2 heli | `LR-SAM-IN`, `PJ-10 / PJ-10 ER`, `533mm HWT-IN`, `RBU-6000`, `76/62 SR`, `AK-630M` | Visakhapatnam-class DDG |
| S4 | `Project 18` | *Cận tương lai:* ~13,000 t / **`144` VLS** / Siêu khu trục phòng không + siêu vượt âm | `ER-SAM-IN`, `VL-SRSAM-IN`, `LR-AShM-IN`, `PJ-10 NG`, `ASROC-LR-IN`, `DEW-IN 30kW` | Project 18 NGD |
| S6 | `IAC-1` | ~45,000 t / **STOBAR (cầu nhảy)** / Hangar: **~30–36 máy bay & heli** | `LR-SAM-IN`, `AK-630M`, `Chaff / IR-IN` | INS Vikrant |
| U1 | `Project 75 / 75I` | ~1,800–2,500 t / **AIP** *(75I)* / 6 ống 533mm / Rất êm | `533mm HWT-Sub`, `3M54E` *(tương đương)*, `ATDS-IN` | Kalvari / Project 75I |
| U2 | `Project 77 SSN` | *Cận tương lai:* ~6,000–8,000 t / Hạt nhân / Tấn công + VLS tên lửa | `533mm HWT-Sub`, `PJ-10` / `3M54E`, `LR-AShM-IN` | Project 77 SSN |
| U3 | `UUV-IN` | Thiết bị lặn tự hành trinh sát & cảnh báo ngầm | *(Trinh sát đáy biển)* | Autonomous UUV |
| A1 | `MH-60R-IN` | Trực thăng ASW/ASuW cao cấp | `TAL-324` / `Mk 54`, `NASM-SR` | MH-60R (IN) |
| A1 | `Ka-31-IN` | **Trực thăng AEW** trên `IAC-1` | *(Cảm biến mạng)* | Ka-31 (IN) |
| A2 | `HALE-ISR-IN` | UAV trinh sát biển tầm cực xa / Mở track cho `PJ-10 ER` & `ASROC-LR-IN` | *(Trinh sát / phao thủy âm)* | SeaGuardian-class |
| A3 | `Rafale M-IN` | Tiêm kích hạm đa năng thế hệ mới trên `IAC-1` | `BVRAAM-Ramjet`, `AAM-IN-BVR`, `ARM-IN-Sup`, `PJ-10 NG` | Rafale M (IN) |
| A3 | `MiG-29K` | Tiêm kích hạm chủ lực hiện tại trên `IAC-1` | `AAM-IN-BVR`, `WVR-IR-IN`, `ARM-IN-Sup`, `PJ-10A` *(tùy biến)* | MiG-29K |
| A4 | *(AEW heli `Ka-31-IN`)* | *Thiếu AEW&C cánh bằng và EW jet chuyên dụng* | — | — |

---

## 3. Ma trận So sánh Cấu trúc Hạm đội 8 Phe (Capability Coverage Matrix)

| Phe | CVN / CATOBAR | STOVL / Drone LHD | DDG Lớn (96+ VLS) | SSN (Hạt nhân) | SSK (AIP / Li-ion) | AEW&C (Cánh bằng / Heli) | EW Jet | Điểm lệch cấu trúc để cân bằng |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :--- |
| **Đại Bàng (Mỹ)** | `CVN-78` | `LHA-8` | `DDG-51` / `DDG(X)` | ✅ (2 lớp) | ❌ | Cánh bằng (`E-2D`) | ✅ (`EA-18G`) | Giá rất đắt; trống SSK vùng nông |
| **Rồng (Trung Quốc)** | `Type 003` | `Type 076` (EMALS) | `Type 055` (112) | ✅ | ✅ (AIP) | Cánh bằng (`KJ-600`) | ✅ (`J-15D`) | Đầy đủ nhất nhưng ASW biển sâu mới lên |
| **Gấu Trắng (Nga)** | ❌ | `Project 23900` | `11442M` (176) | ✅ (SSGN) | ✅ (Kilo/Lada) | Chỉ Heli (`Ka-31`) | ❌ | Siêu mạnh tàu ngầm/tên lửa, yếu không quân |
| **Sư Tử (Bắc Âu)** | ❌ | `CVF-08` | ❌ *(max 72)* | ✅ | ✅ (212CD/A26) | Chỉ Heli (`AW101`) | ❌ | ASW & AIP đỉnh cao, ít ống VLS |
| **Điểu Sư (Địa Trung Hải)** | `CVN-91` | `LHD-Trieste` | *`DDX-IT` (80)* | ✅ | ✅ (S-80/212) | Cánh bằng (`E-2D`) | ❌ | Cân bằng tốt, thiếu tên lửa siêu thanh xa |
| **Hạc Đầu Đỏ (Nhật)** | ❌ | `DDH-183 Mod` | `DDG-179` / `ASEV` | ❌ | ✅ (Li-ion) | Chỉ bờ (`E-2D-JP`) | ❌ | Vua BMD/ASW phòng thủ, không có SSN |
| **Hổ (Hàn Quốc)** | ❌ | `LPH-6111 Mod` | `KDX-III B2` (128) | ❌ | ✅ (+10 VLS!) | Chỉ bờ (`AEW-737`) | ❌ | Kho VLS khổng lồ, chưa có SSN/CVN |
| **Voi (Ấn Độ)** | `IAC-1` (STOBAR) | ❌ | *`Project 18` (144)* | *`P77`* | ✅ (AIP) | Chỉ Heli (`Ka-31`) | ❌ | Tên lửa Mach 3 cực dày, thiếu AEW cánh bằng |

---

## 4. Khuyến nghị Tinh gọn cho Vòng Mô phỏng Đầu tiên (Pruning Guide)

Tổng danh sách trên có khoảng **~120 mục** (14–19 mục/phe). Để tránh loãng khi hiệu chỉnh `point_cost` lần đầu, nên nạp theo **2 đợt**:

1. **Đợt 1 — Core Fleet Loop (`~7–8` phương tiện/phe, tổng `~60` đơn vị):**
   Mỗi phe chọn đúng **1 đại diện cho mỗi ô vai trò cốt lõi**:
   - **Surface (3–4 chiếc):** `USV / Fast Attack` + `Corvette` (nếu có bản sắc) + `Frigate ASW` + `Destroyer DDG` chủ lực.
   - **Subsurface (1–2 chiếc):** `SSK AIP/Li-ion` và/hoặc `SSN`.
   - **Air (2 chiếc):** `1 Trực thăng ASW` + `1 UAV ISR`.
   *(Ví dụ nhanh: Mỹ = `USV-M`, `FFG-62`, `DDG-51 Flt III`, `SSN-774 Blk V`, `MH-60R`, `MQ-9B Sea`; Nga = `Project 22800`, `Project 22350`, `Project 636.3`, `Project 885M`, `Ka-27M`, `UAV-RU`.)*
2. **Đợt 2 — Không quân Hạm & Siêu hạm Cận tương lai:**
   Mở khóa thêm `LHD / Drone Carrier`, `CVN`, `Tiêm kích tàng hình`, `AEW&C`, `EW Jet`, `XLUUV`, và các lớp tàu cận tương lai (`DDG(X)`, `ASEV-2027`, `Project 18`, `Project 77 SSN`) để đo **tác động nhảy vọt của không quân hạm và đạn siêu vượt âm** lên bảng giá `point_cost`.

*(Toàn bộ thông số trọng tải, số ống VLS và sức chứa hangar là ước lượng OSINT phục vụ mô phỏng cân bằng — sẽ được chuẩn hóa theo schema `platforms.json` khi triển khai `SeaCombat.SimCore`.)*
