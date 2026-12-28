# Danh sách Vũ khí Ứng viên cho 8 Phe Hải quân (SeaCombat Simulator)

> **Mục đích:** Tổng hợp toàn bộ các hệ thống vũ khí ứng viên (thời hiện đại & cận tương lai ~2015–2035) cho **8 nước / khối hải quân** để rà soát, tinh gọn và chọn đưa vào `weapons.json` phục vụ chạy mô phỏng cân bằng (`SeaCombat.SimCore`).  
> **Quy ước IP (An toàn pháp lý):** Cột **"Mã dùng trong Game"** chỉ dùng mã định danh quân sự/nhà nước hoặc mã mô tả vai trò trung tính — **tuyệt đối không đưa tên thương mại hay tên nhà thầu** lên UI/tên asset game. Cột **"Tham chiếu OSINT"** chỉ dùng để đối chiếu kỹ thuật nội bộ.

---

## 1. Quy chuẩn 9 Nhóm Vũ khí cho Simulator

| Mã nhóm | Tên nhóm | Vai trò trong mô phỏng |
| :--- | :--- | :--- |
| **G1** | **AShM & Strike** | Chống hạm (cận âm/tàng hình, siêu thanh, siêu vượt âm/ASBM) và tên lửa hành trình tấn công bờ/căn cứ (LACM). |
| **G2** | **SAM (VLS)** | Phòng không tầng xa / đánh chặn đạn đạo (BMD), tầng trung, và SAM **Quad-pack (`vls_size = 0.25`)**. |
| **G3** | **Point Defense & DEW** | Phòng thủ tầm gần: Short-range SAM, Gun CIWS, Laser năng lượng cao (HEL), Vi sóng (HPM), Railgun. |
| **G4** | **Naval Guns** | Pháo hạm chính (57–130mm) & pháo tự động/RWS (20–40mm) chống USV/UAV/bờ gần. |
| **G5** | **ASW & Undersea** | Ngư lôi hạng nặng (533mm), ngư lôi nhẹ (324/400mm), tên lửa mang ngư lôi (ASROC), thủy lôi thông minh, chống ngư lôi hard-kill. |
| **G6** | **Air-to-Air & Air-to-Surface** | Tên lửa không đối không (BVR/WVR), ARM chống radar AESA tàu, AShM phóng từ không quân, tên lửa nhẹ cho trực thăng/UAV diệt USV. |
| **G7** | **Unmanned / Asymmetric Munitions** | Xuồng không người lái tấn công (USV), drone cảm tử (OWA-UAV), UUV/XLUUV mang vũ khí. |
| **G8** | **Soft-Kill & Countermeasures** | Chaff/IR, mồi bẫy vô tuyến chủ động (Active RF Decoy), gây nhiễu EW trên tàu, mồi bẫy/chế áp ngư lôi âm thanh. |
| **G9** | **Coastal Support Payloads** | Các gói hỏa lực/trinh sát chi viện từ bờ có hồi chiêu (chỉ khả dụng ở bản đồ `Littoral`). |

---

## 2. Danh sách Ứng viên chi tiết theo 8 Phe

### Phe 1 — Đại Bàng Đầu Trắng (Mỹ)
*Điểm mạnh lõi:* Mạng lưới dẫn bắn CEC, tên lửa tàng hình tầm xa, phòng không nhiều lớp & không quân hạm/EW toàn diện.

| Nhóm | Mã dùng trong Game (An toàn IP) | Thông số định tính & Vai trò mô phỏng (Tầm / Tốc độ / Đầu dò / VLS) | Tham chiếu OSINT *(nội bộ — không đưa vào UI)* |
| :--- | :--- | :--- | :--- |
| G1 | `RGM-84L` | Tầm trung (~120–240 km) / Cận âm bám biển / ARH / Ống phóng nghiêng hoặc VLS | RGM-84L Harpoon Block II |
| G1 | `AGM-158C / RGM-158C` | Tầm xa (~370–550+ km) / Cận âm **tàng hình cao**, tự né radar / IIR+ESM / VLS `1.0` | LRASM (biến thể không/hải) |
| G1 | `RGM-184A` | Tầm trung (~185+ km) / Cận âm tàng hình, nhỏ gọn cho tàu nhẹ / IIR / Deck-launch | NSM (phiên bản hải quân Mỹ) |
| G1 | `RGM-109E MST` | Tầm rất xa (~1,600 km) / Cận âm dẫn đường cập nhật liên tục / Dual-mode ARH+IIR / VLS `1.0` | Maritime Strike Tomahawk |
| G1 | `CPS-HGB` | Tầm rất xa (>2,700 km) / **Siêu vượt âm** (lướt Mach 5+) / Đạn đạo-lướt / VLS lớn riêng | Conventional Prompt Strike |
| G2 | `RIM-161` | Tầm rất xa (>700–1,200 km) / Siêu thanh cao tầng / Đánh chặn **BMD** & vệ tinh / VLS `1.0` | SM-3 Block IB / IIA |
| G2 | `RIM-174` | Tầm rất xa (~240–370+ km) / Siêu thanh / **Đa năng SAM (CEC) + ASuW** / VLS `1.0` | SM-6 ERAM |
| G2 | `RIM-66M` | Tầm xa (~160 km) / Siêu thanh / Dẫn đường SARH-ARH / VLS `1.0` | SM-2 Block IIIB/IIIC |
| G2 | `RIM-162 Block 2` | Tầm trung (~50+ km) / Siêu thanh cơ động cao / ARH+Datalink / **Quad-pack (`0.25`)** | ESSM Block 2 |
| G3 | `RIM-116 Block 2B` | Tầm gần (~9–10 km) / Siêu thanh / Dual RF+IR / Bệ phóng 21 ống độc lập | RAM Block 2B |
| G3 | `Mk 15 Mod 25` | Tầm rất gần (<2 km) / Pháo 20mm 6 nòng / Radar+EO/IR / Chống tên lửa bám biển & drone | Phalanx CIWS |
| G3 | `Mk 5 HEL` | Tầm gần (~3–5 km) / **Laser 60–150 kW** (`dwell_time_s`, đạn vô hạn) / Chuyên diệt UAV/USV | HELIOS / ODIN class laser |
| G4 | `Mk 45 Mod 4` | Pháo chính 127mm / Tầm ~24–37 km (đạn tăng tầm) / Đa năng mặt nước & bờ | 5"/62 Mk 45 Mod 4 |
| G4 | `Mk 110 (57mm)` | Pháo 57mm bắn nhanh / Chống xuồng cao tốc, USV & UAV nhỏ | 57mm Mk 110 |
| G4 | `Mk 38 (30mm)` | Pháo tự động ổn định 30mm / Cận chiến chống USV bầy đàn | Mk 38 Mod 3/4 |
| G5 | `Mk 48 Mod 7` | Ngư lôi hạng nặng 533mm / Tầm ~38–50 km / Dây dẫn + thủy âm chủ/bị động | Mk 48 ADCAP Mod 7 |
| G5 | `Mk 54 Mod 1` | Ngư lôi nhẹ 324mm / Săn ngầm vùng nông từ tàu/trực thăng/MPA | Mk 54 LWT |
| G5 | `RUM-139C` | Tên lửa mang ngư lôi (`VL-ASROC`) / Tầm ~22–28 km / VLS `1.0` | Vertical Launch ASROC |
| G5 | `Mk 67 Smart Mine` | Thủy lôi tự hành phóng từ tàu ngầm (SLMM) / Khóa vùng eo biển | Mk 67 SLMM |
| G5 | `Mk 58 CRAW` | Ngư lôi mini phòng thủ / Đánh chặn ngư lôi hard-kill *(ứng viên cận tương lai)* | Compact Rapid Attack Weapon |
| G6 | `AIM-174B` | AAM tầm siêu xa (>300–400 km) / Siêu thanh / ARH+CEC / Mang bởi tiêm kích hạm | Air-launched SM-6 |
| G6 | `AIM-120D / AIM-260` | BVR AAM (~160–200+ km) / Siêu thanh / ARH / Tiêm kích hạm | AMRAAM / JATM |
| G6 | `AIM-9X` | WVR AAM (~15–35 km) / Cơ động cao / IIR / Phòng vệ tiêm kích | Sidewinder Block II |
| G6 | `AGM-88G` | Tên lửa **chống bức xạ (ARM)** tầm xa (~150–300 km) / Diệt radar AESA tàu địch | AARGM-ER |
| G6 | `AGM-114 / 179` | Tên lửa nhẹ cho trực thăng/UAV (~8–16 km) / Laser-ARH / Chuyên diệt USV | Hellfire / JAGM |
| G7 | `USV-M` | Xuồng không người lái cỡ vừa / Trinh sát mở rộng mạng CEC + mang ống phóng tên lửa/mồi | Medium USV concept |
| G7 | `OWA-UAV-US` | Drone cảm tử tầm trung / Tầm ~100–300 km / Nhỏ, khó phát hiện / Hút đạn VLS | Loitering munition class |
| G8 | `Mk 53 Active Decoy` | Mồi bẫy vô tuyến chủ động (bay lơ lửng giả dạng tàu) / Soft-kill AShM | Nulka |
| G8 | `Mk 36` | Phóng mồi bẫy Chaff / IR / Phản ứng nhanh chống đầu dò pha cuối | SRBOC |
| G8 | `AN/SLQ-32(V)7` | Hệ thống EW chủ động & gây nhiễu DRFM trên tàu / Chế áp radar & đầu dò tên lửa | SEWIP Block 3 |
| G8 | `AN/SLQ-25E` | Mồi bẫy ngư lôi kéo theo (phát tín hiệu âm thanh giả) | Nixie |
| G9 | `RGM-184A Coastal` | Gói chi viện bờ: loạt tên lửa chống hạm tàng hình tầm ~185 km | NMESIS Coastal battery |
| G9 | `RGM-109E Coastal` | Gói chi viện bờ: loạt tên lửa hành trình tầm xa | Typhon / MRC battery |
| G9 | `MPA-8 Recon` | Gói chi viện trinh sát: tuần tra biển tầm xa, thả phao thủy âm mở track ngầm | P-8A Maritime Patrol |

---

### Phe 2 — Rồng (Trung Quốc)
*Điểm mạnh lõi:* Tên lửa tầm xa/siêu vượt âm mật độ cao, VLS cỡ lớn (`850mm`), hệ sinh thái A2/AD bờ & bầy đàn UAV/USV mạnh.

| Nhóm | Mã dùng trong Game (An toàn IP) | Thông số định tính & Vai trò mô phỏng (Tầm / Tốc độ / Đầu dò / VLS) | Tham chiếu OSINT *(nội bộ — không đưa vào UI)* |
| :--- | :--- | :--- | :--- |
| G1 | `YJ-83J` | Tầm trung (~180 km) / Cận âm bám biển / ARH / Vũ khí tiêu chuẩn tàu nhẹ | YJ-83 / C-802A family |
| G1 | `YJ-18` | Tầm xa (~400–540 km) / **2 pha: hành trình cận âm, pha cuối siêu thanh Mach 3** / VLS `1.0` | YJ-18 |
| G1 | `YJ-12` | Tầm xa (~400 km) / Siêu thanh toàn hành trình (Mach 3+) / Khó đánh chặn | YJ-12 |
| G1 | `YJ-21` | Tầm siêu xa (~1,000–1,500 km) / **Đạn đạo siêu vượt âm (Mach 6–10)** / VLS cỡ lớn | YJ-21 |
| G1 | `CJ-10 / 100` | Tầm rất xa (~1,500–2,000 km) / Hành trình tấn công bờ & mục tiêu lớn | CJ-10 / DF-100 naval |
| G2 | `HHQ-9B/C` | Tầm xa (~200–260 km) / Siêu thanh / Chống máy bay & AShM / VLS `1.0` | HHQ-9B/C |
| G2 | `HQ-26` | Tầm rất xa (>400–600 km) / Đánh chặn tầng cao & **BMD** / VLS `1.0` | HQ-26 *(ứng viên cận tương lai)* |
| G2 | `HHQ-16C/FE` | Tầm trung (~40–160 km) / Siêu thanh / Dẫn đường datalink+ARH / VLS `1.0` | HHQ-16 series |
| G2 | `FM-3000N / DK-10A` | Tầm trung (~30–50 km) / Cơ động cao / **Quad-pack (`0.25`)** chống bão hòa | FM-3000N / DK-10A |
| G3 | `HHQ-10` | Tầm gần (~9 km) / Dual RF+IR / Bệ phóng 18–24 ống trên DDG/Frigate | HQ-10 / FL-3000N |
| G3 | `H/PJ-11` | Tầm rất gần (<3 km) / Pháo **30mm 11 nòng** tốc độ bắn cực cao / CIWS | Type 1130 CIWS |
| G3 | `LW-30N HEL` | Tầm gần (~3–5 km) / **Laser phòng thủ** (`dwell_time_s`) / Dọn bầy đàn UAV/USV | Shipborne Laser class |
| G4 | `H/PJ-45` | Pháo chính 130mm / Tầm ~30+ km / Hỏa lực mạnh trên khu trục lớn | H/PJ-45 130mm |
| G4 | `H/PJ-26` | Pháo 76mm bắn nhanh / Trang bị Frigate & Corvette | H/PJ-26 76mm |
| G4 | `H/PJ-17` | Pháo tự động ổn định 30mm / Chống USV & xuồng nhỏ | H/PJ-17 30mm |
| G5 | `Yu-6 / 10` | Ngư lôi hạng nặng 533mm / Dây dẫn + đầu dò thủy âm / SSK & SSN | Yu-6 / Yu-10 |
| G5 | `Yu-7 / 11` | Ngư lôi nhẹ 324mm / Săn ngầm từ trực thăng, MPA & tàu mặt nước | Yu-7 / Yu-11 |
| G5 | `Yu-8` | Tên lửa mang ngư lôi (`VL-ASROC`) / Tầm ~30–50 km / VLS `1.0` | Yu-8 |
| G5 | `EM-52 / 56` | Thủy lôi tên lửa phóng thẳng đứng từ đáy biển (Rising mine) / Khóa eo biển | EM-52 / EM-56 |
| G6 | `PL-17` | AAM tầm siêu xa (>300–400 km) / Chuyên săn AEW&C & máy bay EW | PL-17 |
| G6 | `PL-15` | BVR AAM (~150–200+ km) / Động cơ xung kép / ARH AESA | PL-15 |
| G6 | `PL-10` | WVR AAM (~20 km) / Cơ động cao / IIR | PL-10 |
| G6 | `YJ-91 / LD-10` | Tên lửa **chống bức xạ (ARM)** siêu thanh / Diệt radar AESA tàu | YJ-91 / LD-10 |
| G6 | `YJ-12 / 21K` | AShM siêu thanh / siêu vượt âm phóng từ oanh tạc cơ/tiêm kích hải quân | YJ-12 / YJ-21K |
| G6 | `YJ-9 / KD-10` | Tên lửa nhẹ cho trực thăng/UAV (~15–20 km) / Chuyên diệt USV & xuồng nhanh | YJ-9 / KD-10 |
| G7 | `USV-CN` | Xuồng không người lái cỡ vừa / Trinh sát & phóng drone/tên lửa tầm gần | Armed USV class |
| G7 | `OWA-UAV-CN` | Drone cảm tử bầy đàn phóng từ tàu mẹ/LHD / Đánh bão hòa VLS | Loitering swarm UAV |
| G8 | `Type 726-4` | Ống phóng mồi bẫy Chaff / IR / Phản ứng nhanh đa góc | Type 726-4 decoy |
| G8 | `Shipborne Active EW` | Tổ hợp gây nhiễu DRFM trên DDG/Frigate / Suy giảm đầu dò ARH địch | Type 726/ECM suite |
| G8 | `Acoustic Decoy-CN` | Mồi bẫy & pháo phản ngư lôi âm thanh | Acoustic decoy suite |
| G9 | `DF-21D / 26B ASBM` | Gói chi viện bờ: **đạn đạo chống hạm tầm rất xa** (đòi hỏi track ISR/CEC chuẩn) | DF-21D / DF-26B |
| G9 | `YJ-12B Coastal` | Gói chi viện bờ: loạt tên lửa siêu thanh chống hạm ven bờ | YJ-12B battery |
| G9 | `Coastal Drone Swarm` | Gói chi viện bờ: đợt bầy đàn OWA-UAV hút đạn VLS | Coastal UAV swarm |
| G9 | `MPA-KQ200` | Gói chi viện trinh sát: tuần tra biển săn ngầm & mở track mặt nước | KQ-200 / Y-8Q MPA |

---

### Phe 3 — Gấu Trắng (Nga)
*Điểm mạnh lõi:* Sát thủ tàu ngầm (SSN/SSK), tên lửa siêu vượt âm/siêu thanh quá cỡ nhét trên cả tàu hộ vệ cỡ nhỏ.

| Nhóm | Mã dùng trong Game (An toàn IP) | Thông số định tính & Vai trò mô phỏng (Tầm / Tốc độ / Đầu dò / VLS) | Tham chiếu OSINT *(nội bộ — không đưa vào UI)* |
| :--- | :--- | :--- | :--- |
| G1 | `3M54 / 3M54T` | Tầm xa (~440–660 km) / 2 pha: cận âm + **lao cuối siêu thanh Mach 2.9** / VLS `1.0` | Kalibr-NK/PL anti-ship |
| G1 | `3M55 / P-800` | Tầm xa (~300–600 km) / Siêu thanh Mach 2.5 / Đầu đạn nặng / VLS lớn | Oniks / Yakhont |
| G1 | `3M22` | Tầm rất xa (~600–1,000 km) / **Siêu vượt âm scramjet (Mach 7–9)** / Khó đánh chặn cực cao | Tsirkon |
| G1 | `3M24U` | Tầm trung (~260 km) / Cận âm bám biển / Rẻ, gắn được số lượng lớn trên tàu nhỏ | Uran / Kh-35U |
| G1 | `3M14` | Tầm rất xa (~1,500–2,500 km) / Hành trình tấn công bờ/căn cứ (LACM) | Kalibr land-attack |
| G2 | `48N6DM / 40N6M` | Tầm rất xa (~250–380 km) / Siêu thanh / Bảo vệ khu vực rộng | S-300F/S-400 naval class |
| G2 | `9M96E2` | Tầm xa (~120 km) / Siêu thanh cơ động cao / ARH / VLS `1.0` | Poliment-Redut long SAM |
| G2 | `9M96E` | Tầm trung (~40–50 km) / Cơ động cao / ARH / VLS `1.0` | Poliment-Redut med SAM |
| G2 | `9M100` | Tầm gần (~15 km) / Nhỏ gọn / **Quad-pack (`0.25`)** chống bão hòa | 9M100 Redut |
| G3 | `3M89M CIWS` | Tổ hợp **Pháo 30mm kép + Tên lửa ngắn (8–10 km)** / Phòng thủ 2 lớp tích hợp | Pantsir-M |
| G3 | `AK-630M / M-2` | Tầm rất gần (<2–4 km) / Pháo 30mm 6 nòng (hoặc kép 12 nòng) / CIWS | AK-630M / Duet |
| G4 | `A-192M` | Pháo chính 130mm / Tầm ~23–30 km / Gắn trên Frigate Project 22350 | A-192M Armat |
| G4 | `A-190` | Pháo 100mm bắn nhanh / Gắn trên Corvette & Frigate | A-190 Universal |
| G4 | `AK-176MA` | Pháo 76mm tàng hình / Gắn trên Corvette & tàu tấn công nhanh | AK-176MA |
| G5 | `UGST` | Ngư lôi hạng nặng 533mm / Tầm ~50 km / Tốc độ cao, dây dẫn + thủy âm | Fizik / UGST |
| G5 | `VA-111` | Ngư lôi **siêu khoang (200 hải lý/giờ)** / Tầm ngắn (~10–15 km) / Không thể né | Shkval |
| G5 | `MTT / MPT-1` | Ngư lôi nhẹ 324mm / Chống ngầm & chống ngư lôi cỡ nhỏ | Paket-NK MTT |
| G5 | `91RT2` | Tên lửa mang ngư lôi (`VL-ASROC`) / Tầm ~40–50 km / VLS `1.0` | Otvet / Kalibr-ASW |
| G5 | `M-15` | Ngư lôi **hard-kill đánh chặn ngư lôi** / Cận tàu bảo vệ mặt nước | Paket-NK M-15 |
| G6 | `R-37M` | AAM tầm siêu xa (>300 km) / Siêu thanh / Chuyên diệt AEW&C/máy bay tuần tra | R-37M |
| G6 | `R-77M` | BVR AAM (~160+ km) / Động cơ xung kép / ARH | R-77M |
| G6 | `R-74M` | WVR AAM (~25–40 km) / Cơ động cao / IIR | R-74M |
| G6 | `Kh-31PD` | Tên lửa **chống bức xạ (ARM)** siêu thanh / Tầm ~250 km | Kh-31PD |
| G6 | `Kh-35U / Kh-32` | AShM phóng từ máy bay (Kh-32 tốc độ Mach 4+ tầm rất xa) | Kh-35U / Kh-32 |
| G6 | `Izdeliye 305` | Tên lửa nhẹ chính xác cao cho trực thăng (~15 km) / Diệt USV & tàu nhỏ | LMUR / Izdeliye 305 |
| G7 | `OWA-UAV-RU` | Drone cảm tử chi phí thấp / Bầy đàn tiêu hao VLS đối phương | Geran/Lancet navalized |
| G7 | `USV-RU` | Xuồng không người lái tấn công ven bờ *(ứng viên cận tương lai)* | Unmanned strike boat |
| G8 | `PK-10` | Phóng mồi bẫy Chaff / IR / Phản ứng tầm gần | PK-10 Smely |
| G8 | `TK-25E EW` | Hệ thống gây nhiễu EW điện tử trên tàu | TK-25E |
| G8 | `MG-74` | Mồi bẫy âm thanh phản ngư lôi phóng từ tàu ngầm | MG-74 Korund |
| G9 | `3M55 Coastal` | Gói chi viện bờ: loạt tên lửa siêu thanh chống hạm | Bastion-P |
| G9 | `3M24 Coastal` | Gói chi viện bờ: loạt tên lửa cận âm mật độ cao | Bal battery |
| G9 | `Coastal Drone Swarm` | Gói chi viện bờ: đợt drone cảm tử hút đạn phòng không | OWA-UAV coastal swarm |
| G9 | `MPA-Il38N` | Gói chi viện trinh sát: tuần tra biển săn ngầm & chỉ thị mục tiêu | Il-38N MPA |

---

### Phe 4 — Sư Tử (Bắc Âu / Biển Bắc: Anh – Đức – Hà Lan – Thụy Điển – Na Uy)
*Điểm mạnh lõi:* Chuyên gia chống ngầm (ASW), tàu tàng hình ven bờ, tàu ngầm AIP êm nhất thế giới & SAM Quad-pack phóng lạnh.

| Nhóm | Mã dùng trong Game (An toàn IP) | Thông số định tính & Vai trò mô phỏng (Tầm / Tốc độ / Đầu dò / VLS) | Tham chiếu OSINT *(nội bộ — không đưa vào UI)* |
| :--- | :--- | :--- | :--- |
| G1 | `RGM-184A` | Tầm trung (~185+ km) / Cận âm tàng hình / IIR / Tiêu chuẩn Na Uy–Anh–Đức | NSM |
| G1 | `Rb 15 Mk4` | Tầm xa (~250–300 km) / Cận âm bám biển, kháng nhiễu cao / ARH | RBS15 Mk4 |
| G1 | `FC/ASW-Sub & Sup` | *Ứng viên cận tương lai:* cặp tên lửa tàng hình cận âm & siêu thanh (Mach 3+) | FC/ASW program |
| G1 | `UGM-109E` | Tầm rất xa (~1,600 km) / Hành trình phóng từ SSN Anh | Tomahawk (RN SSN) |
| G2 | `RIM-66M` | Tầm xa (~160 km) / Siêu thanh / Khu trục phòng không Hà Lan–Đức | SM-2 Block IIIA/B |
| G2 | `LR-SAM-45` | Tầm xa (~120+ km) / Cơ động cao / Phòng không khu vực cho tàu Type 45 | PAAMS / Aster-class SAM |
| G2 | `RIM-162 Block 2` | Tầm trung (~50+ km) / ARH / **Quad-pack (`0.25`)** | ESSM Block 2 |
| G2 | `VL-MRSAM-26` | Tầm trung (~25–45 km) / **Phóng lạnh, Quad-pack (`0.25`)** cực nhanh | CAMM / Sea Ceptor |
| G2 | `VL-IRSAM-DE` | Tầm gần–trung (~25–40 km) / Đầu dò IIR chống mục tiêu tàng hình | IRIS-T SLM naval |
| G3 | `RIM-116 Block 2` | Tầm gần (~9–10 km) / Dual RF+IR / Tàu hộ vệ Đức | RAM Block 2 |
| G3 | `Mk 15` | Tầm rất gần (<2 km) / Pháo 20mm CIWS / Tàu Anh | Phalanx |
| G3 | `30mm-GK` | Tầm gần (<3 km) / Pháo 30mm đạn nổ mảnh (AHEAD) chống drone | Goalkeeper/30mm AHEAD |
| G3 | `HEL-UK 50kW` | Tầm gần (~3 km) / **Laser phòng không/USV** (`dwell_time_s`, đạn vô hạn) | DragonFire class |
| G4 | `Mk 45` | Pháo chính 127mm / Tầm ~24–37 km | 127mm Mk 45 |
| G4 | `127/64 LW` | Pháo 127mm dẫn đường tầm xa / Khu trục & khinh hạm Đức–Hà Lan | 127/64 LW |
| G4 | `Mk 3 57mm` | Pháo 57mm tháp pháo **tàng hình** (Corvette Visby) | Bofors 57mm Mk 3 |
| G4 | `30mm RWS` | Pháo tự động 30mm ổn định chống USV/UAV | DS30M / MLG 27 |
| G5 | `533mm HWT-UK` | Ngư lôi hạng nặng 533mm / **Tốc độ rất cao (~80 hải lý/giờ)** / SSN | Spearfish Mod 1 |
| G5 | `DM2A4` | Ngư lôi hạng nặng 533mm / **Cáp quang + điện cực êm** / SSK Type 212CD | SeaHake mod4 |
| G5 | `Tp 47` | Ngư lôi hạng nhẹ **400mm** chuyên dụng **vùng nước nông/eo biển** | Torpedo 47 |
| G5 | `324mm LWT-EU` | Ngư lôi nhẹ 324mm chống ngầm tiêu chuẩn | Sting Ray Mod 1 / MU90 |
| G5 | `Smart Littoral Mine` | Thủy lôi thông minh vùng nông / Tương thích tàu ngầm AIP & UUV | Sea mine class |
| G6 | `BVRAAM-Ramjet` | BVR AAM tầm xa (~180–200 km) / **Động cơ Ramjet** (vùng diệt chắc lớn) | Meteor |
| G6 | `AIM-120D` | BVR AAM (~160 km) / ARH / F-35B | AMRAAM |
| G6 | `WVR-IR-EU` | WVR AAM (~25 km) / Cơ động cao / IIR | IRIS-T / ASRAAM |
| G6 | `AGM-184J` | AShM tàng hình phóng trong khoang F-35B (~200+ km) | JSM |
| G6 | `Light-AShM-Heli` | Tên lửa chống xuồng/USV hạng nhẹ cho trực thăng (~20–25 km) | Sea Venom / Martlet |
| G7 | `USV-North` | Xuồng không người lái trinh sát, gỡ mìn & mang tên lửa nhẹ | Littoral USV |
| G7 | `XLUUV-EU` | Thiết bị lặn không người lái cỡ lớn / Trinh sát ngầm, mồi bẫy, rải mìn | XLUUV concept |
| G8 | `MASS-EU` | Bệ phóng mồi bẫy đa phổ (RF/IR/Laser) tự động | MASS |
| G8 | `Active RF Decoy` | Mồi bẫy vô tuyến chủ động chống AShM | Siren / Active decoy |
| G8 | `Sub Acoustic Decoy` | Mồi bẫy âm thanh bảo vệ SSK/SSN | Tau / Sub decoy |
| G9 | `Rb 15 Coastal` | Gói chi viện bờ: loạt tên lửa chống hạm tầm ~250 km | RBS15 Coastal |
| G9 | `RGM-184A Coastal` | Gói chi viện bờ: loạt tên lửa tàng hình tầm ~185 km | NSM Coastal |
| G9 | `MPA-8 Recon` | Gói chi viện trinh sát: tuần tra săn ngầm Biển Bắc | P-8A / Atlantic |

---

### Phe 5 — Bò Tót / Điểu Sư (Tây Âu – Địa Trung Hải: Pháp – Ý – Tây Ban Nha)
*Điểm mạnh lõi:* Tàu tàng hình tinh gọn, phòng không phản ứng cực nhanh (có BMD), CIWS pháo dẫn đường tầm xa 8 km & mạng ngư lôi 360°.

| Nhóm | Mã dùng trong Game (An toàn IP) | Thông số định tính & Vai trò mô phỏng (Tầm / Tốc độ / Đầu dò / VLS) | Tham chiếu OSINT *(nội bộ — không đưa vào UI)* |
| :--- | :--- | :--- | :--- |
| G1 | `MM40-B3C` | Tầm trung (~200 km) / Cận âm bám biển, kháng nhiễu cao / ARH | Exocet MM40 Block 3C |
| G1 | `AShM-IT Mk2E` | Tầm xa (~350+ km) / Cận âm dẫn đường 2 chiều / ARH+IIR | Teseo Mk2/E |
| G1 | `FC/ASW-Sub & Sup` | *Ứng viên cận tương lai:* cặp tàng hình cận âm & siêu thanh Mach 3+ | FC/ASW program |
| G1 | `MdCN-N` | Tầm rất xa (~1,000+ km) / Hành trình tấn công bờ từ tàu/SSN | MdCN / Scalp Naval |
| G2 | `SAM-30 B1NT` | Tầm xa (~120–150 km) / Cơ động cao / **Khu vực + đánh chặn BMD** | Aster 30 B1NT |
| G2 | `SAM-15 EC` | Tầm trung (~40+ km) / Tự vệ đa hướng phản ứng nhanh | Aster 15 EC |
| G2 | `VL-MRSAM-IT` | Tầm trung (~25–45 km) / Phóng lạnh **Quad-pack (`0.25`)** | CAMM-ER naval |
| G2 | `VL-MSAM-FR` | Tầm gần–trung (~20–30 km) / Nhỏ gọn, chống tên lửa bám biển | VL MICA NG |
| G3 | `76/62 Guided-CIWS` | Tầm trung–gần (**~8 km** — vượt trội CIWS pháo thường!) / **Đạn có điều khiển RF** | 76/62 Strales / DART |
| G3 | `40mm Rapid-CIWS` | Tầm gần (~4 km) / Pháo 40mm tốc độ bắn nhanh chống UAV/USV | Twin 40L70 / RapidFire |
| G3 | `HEL-FR 50kW` | Tầm gần (~3 km) / **Laser phòng thủ** (`dwell_time_s`) | HELMA-P class |
| G4 | `127/64 LW` | Pháo 127mm bắn **đạn dẫn đường tầm siêu xa (~80 km!)** | 127/64 Vulcano |
| G4 | `76/62 SR` | Pháo đa năng 76mm bắn nhanh tiêu chuẩn Địa Trung Hải | 76/62 Super Rapido |
| G4 | `20mm RWS-FR` | Pháo tự động 20mm điều khiển từ xa chống USV | Narwhal 20mm |
| G5 | `F21` | Ngư lôi hạng nặng 533mm / Tầm ~50 km / Dây dẫn + thủy âm thế hệ mới | F21 Artemis |
| G5 | `533mm HWT-IT` | Ngư lôi hạng nặng 533mm / Tầm ~50 km / Khóa mục tiêu kép | Black Shark Advanced |
| G5 | `MU90` | Ngư lôi nhẹ 324mm / Săn ngầm **+ biến thể hard-kill chống ngư lôi** | MU90 Impact |
| G5 | `ASROC-IT` | Tên lửa mang ngư lôi (`ASROC`) / Tầm ~35–55 km / Săn ngầm tầm xa | MILAS |
| G6 | `BVRAAM-Ramjet` | BVR AAM (~180–200 km) / Ramjet / Không quân hạm Rafale M | Meteor |
| G6 | `AAM-NG-FR` | BVR/WVR AAM (~60–80 km) / Dual RF+IR | MICA NG |
| G6 | `AM39-B2M` | AShM phóng từ tiêm kích (~70 km) / Cận âm bám biển | Exocet AM39 |
| G6 | `SCALP-N` | Tên lửa hành trình tàng hình phóng từ tiêm kích (~500 km) | SCALP-EG |
| G6 | `Light-AShM-Heli` | Tên lửa chống USV/tàu nhẹ cho trực thăng (~25–40 km) | Marte ER / ANL |
| G7 | `USV-Med` | Xuồng không người lái trinh sát & tấn công ven bờ | Unmanned combat boat |
| G7 | `UCAV-N` | Drone chiến đấu trên tàu sân bay/LHD *(ứng viên cận tương lai)* | Naval UCAV |
| G8 | `NGDS-EU` | Bệ phóng mồi bẫy tự động (RF/IR/Acoustic) thế hệ mới | NGDS / SCLAR-H |
| G8 | `Active EW-Med` | Hệ thống gây nhiễu chủ động DRFM tích hợp | Nettuno-4100 class |
| G8 | `Broadband Acoustic Jammer` | Thiết bị chế áp âm thanh ngư lôi **360°** | Canto-V / Anti-torpedo |
| G9 | `MM40 Coastal` | Gói chi viện bờ: loạt tên lửa chống hạm tầm ~200 km | Coastal Exocet |
| G9 | `AShM-IT Coastal` | Gói chi viện bờ: loạt tên lửa tầm xa ~350 km | Coastal Teseo |
| G9 | `MPA-ATL2 Recon` | Gói chi viện trinh sát: tuần tra săn ngầm Địa Trung Hải | Atlantique 2 MPA |

---

### Phe 6 — Hạc Đầu Đỏ (Nhật Bản)
*Điểm mạnh lõi:* Vua ASW & BMD, tàu ngầm pin Lithium-ion cực êm, tên lửa hành trình/siêu thanh tàng hình nội địa & **Railgun** thử nghiệm.

| Nhóm | Mã dùng trong Game (An toàn IP) | Thông số định tính & Vai trò mô phỏng (Tầm / Tốc độ / Đầu dò / VLS) | Tham chiếu OSINT *(nội bộ — không đưa vào UI)* |
| :--- | :--- | :--- | :--- |
| G1 | `Type 17` | Tầm trung–xa (~200–400 km) / Cận âm bám biển / ARH+IIR | Type 17 (SSM-2) |
| G1 | `Type 12 Mod` | Tầm rất xa (**~1,000+ km**) / Cận âm **tàng hình**, đa năng hạm/không/bờ | Upgraded Type 12 |
| G1 | `Type 90` | Tầm trung (~150–200 km) / Cận âm tiêu chuẩn trên tàu đời cũ hơn | Type 90 (SSM-1B) |
| G1 | `HVGP-N` | Tầm xa (~500–900+ km) / **Đầu đạn lướt siêu vượt âm** *(cận tương lai)* | Hyper Velocity Gliding Projectile |
| G1 | `RGM-109E` | Tầm rất xa (~1,600 km) / Hành trình tấn công tầm xa trên khu trục | Tomahawk (JMSDF) |
| G2 | `RIM-161` | Tầm rất xa (>700–1,200 km) / Đánh chặn **BMD** chủ lực | SM-3 Block IB/IIA |
| G2 | `RIM-174` | Tầm rất xa (~240–370+ km) / SAM+ASuW đa năng (CEC) | SM-6 |
| G2 | `RIM-66M` | Tầm xa (~160 km) / Siêu thanh | SM-2 |
| G2 | `Type 23 A-SAM` | Tầm trung–xa (>80–150 km) / ARH / **Hỗ trợ Quad-pack/mật độ cao** | Type 23 / New A-SAM |
| G2 | `RIM-162 Block 2` | Tầm trung (~50+ km) / **Quad-pack (`0.25`)** | ESSM Block 2 |
| G3 | `RIM-116 Block 2` | Tầm gần (~9–10 km) / Dual RF+IR | SeaRAM |
| G3 | `Mk 15` | Tầm rất gần (<2 km) / Pháo 20mm CIWS | Phalanx |
| G3 | `Railgun-JP 40mm` | **Pháo điện từ (Railgun)** / Sơ tốc cực cao (Mach 6–7) / Diệt tên lửa siêu vượt âm & USV *(cận tương lai)* | ATLA Naval Railgun |
| G4 | `Mk 45` | Pháo chính 127mm / Tầm ~24–37 km | 127mm Mk 45 |
| G4 | `76mm` | Pháo 76mm bắn nhanh (lớp tàu nhỏ/hỗ trợ) | 76mm Oto Melara |
| G4 | `30mm RWS` | Pháo tự động 30mm chống USV/UAV | Remote 30mm |
| G5 | `Type 18` | Ngư lôi hạng nặng 533mm / Săn ngầm cực êm trên SSK pin Li-ion | Type 18 HWT |
| G5 | `Type 12 LWT` | Ngư lôi nhẹ 324mm / Chuyên trị vùng nước nông/tầng nhiệt | Type 12 LWT |
| G5 | `Type 07 VL-ASROC` | Tên lửa mang ngư lôi (`VL-ASROC`) / Tầm **~30+ km** / VLS `1.0` | Type 07 VL-ASROC |
| G6 | `AAM-4B` | BVR AAM (~120 km) / Đầu dò AESA | AAM-4B |
| G6 | `JNAAM` | BVR AAM tầm xa (~180+ km) / **Ramjet + AESA** *(ứng viên cận tương lai)* | Joint New AAM |
| G6 | `AAM-5B` | WVR AAM (~25–35 km) / Cơ động cao / IIR | AAM-5B |
| G6 | `ASM-3A` | AShM **siêu thanh Ramjet (Mach 3+)** / Tầm ~300–400 km / ARH+chống bức xạ | ASM-3A |
| G6 | `AGM-184J` | AShM tàng hình phóng từ F-35B trên tàu Izumo (~200+ km) | JSM |
| G7 | `OZZ-5 UUV` | Thiết bị lặn không người lái trinh sát, dò thủy lôi & cảnh báo ngầm | OZZ-5 UUV |
| G7 | `USV-JP` | Xuồng không người lái trinh sát/cảm biến mở rộng | Modular USV concept |
| G8 | `Mk 36` | Phóng mồi bẫy Chaff / IR | SRBOC |
| G8 | `Active RF Decoy` | Mồi bẫy vô tuyến chủ động chống AShM | Active decoy suite |
| G8 | `NOLQ-3D EW` | Hệ thống gây nhiễu điện tử chủ động trên khu trục/khinh hạm | NOLQ-3D |
| G8 | `FAJ / MOD Acoustic Decoy` | Mồi bẫy âm thanh phản ngư lôi trên SSK Li-ion | Acoustic countermeasure |
| G9 | `Type 12 Mod Coastal` | Gói chi viện bờ: loạt tên lửa tàng hình tầm xa ~1,000 km | Upgraded Type 12 Coastal |
| G9 | `HVGP Coastal` | Gói chi viện bờ: đợt đầu đạn lướt siêu vượt âm | HVGP Coastal |
| G9 | `MPA-P1 Recon` | Gói chi viện trinh sát: **máy bay săn ngầm chuyên dụng tầm xa** | Kawasaki P-1 MPA |

---

### Phe 7 — Hổ (Hàn Quốc)
*Điểm mạnh lõi:* "Kho vũ khí nổi" mật độ VLS cực dày (KVLS-II), SSK AIP mang ống VLS bắn tên lửa hành trình/đạn đạo độc nhất vô nhị.

| Nhóm | Mã dùng trong Game (An toàn IP) | Thông số định tính & Vai trò mô phỏng (Tầm / Tốc độ / Đầu dò / VLS) | Tham chiếu OSINT *(nội bộ — không đưa vào UI)* |
| :--- | :--- | :--- | :--- |
| G1 | `SSM-700K` | Tầm trung (~180 km) / Cận âm bám biển / ARH | Haeseong / C-Star |
| G1 | `K-SLCM-3` | Tầm rất xa (~1,000–1,500 km) / Hành trình tấn công tầm xa từ VLS tàu/SSK | Hyunmoo-3 family |
| G1 | `K-AShM-Sup` | Tầm xa (~300–500 km) / **Siêu thanh (Mach 2.5–3)** / VLS KVLS-II *(cận tương lai)* | Korean supersonic AShM |
| G1 | `K-SLBM-4` | Tầm xa (~500–800 km) / **Tên lửa đạn đạo phóng từ SSK AIP có VLS!** | Hyunmoo-4-4 |
| G2 | `RIM-161` | Tầm rất xa (>700 km) / Đánh chặn **BMD** trên khu trục KDX-III B-II | SM-3 |
| G2 | `RIM-174` | Tầm rất xa (~240–370+ km) / Đa năng SAM+ASuW | SM-6 |
| G2 | `L-SAM-N` | Tầm xa (~150+ km) / Đánh chặn tầm cao & chống đạn đạo *(cận tương lai)* | Naval L-SAM |
| G2 | `M-SAM-N` | Tầm trung (~40–50 km) / Phóng lạnh cơ động cao | Naval Cheongung |
| G2 | `K-SAAM` | Tầm gần–trung (~20–30 km) / **Quad-pack (`0.25`)** chống tên lửa bám biển | Haegung |
| G3 | `CIWS-II (30mm AESA)` | Tầm gần (<3–4 km) / Pháo 30mm 7 nòng dẫn bắn **radar AESA** / Diệt drone & AShM | CIWS-II |
| G3 | `RIM-116` | Tầm gần (~9–10 km) / Dual RF+IR | RAM |
| G3 | `HEL-KR` | Tầm gần (~3 km) / **Laser phòng thủ** (`dwell_time_s`) *(cận tương lai)* | Naval Laser Block-I |
| G4 | `Mk 45` | Pháo chính 127mm / Tầm ~24–37 km | 127mm Mk 45 |
| G4 | `76/62` | Pháo đa năng 76mm bắn nhanh | 76mm naval gun |
| G4 | `40mm Twin Gun-KR` | Pháo kép 40mm bắn nhanh trên tàu hộ vệ/corvette | Nobong 40mm |
| G5 | `K761` | Ngư lôi hạng nặng 533mm / Tầm ~50 km / Dây dẫn + thủy âm | Tiger Shark |
| G5 | `K745` | Ngư lôi nhẹ 324mm / Săn ngầm tiêu chuẩn | Blue Shark |
| G5 | `K745A1` | Tên lửa mang ngư lôi (`VL-ASROC`) / Tầm ~20–30 km / VLS `1.0` | Red Shark |
| G6 | `BVRAAM-Ramjet` | BVR AAM (~180–200 km) / Ramjet | Meteor *(trên tiêm kích Hàn)* |
| G6 | `AIM-120D` | BVR AAM (~160 km) / ARH | AMRAAM |
| G6 | `WVR-IR-KR` | WVR AAM (~25 km) / Cơ động cao / IIR | IRIS-T / AIM-9X |
| G6 | `K-AShM-Air` | AShM phóng từ không quân (~300+ km) / Cận âm–tàng hình *(cận tương lai)* | Air-launched K-AShM |
| G6 | `2.75in Guided Rocket-KR` | Rocket dẫn đường giá rẻ (~8 km) / **Chuyên dọn bầy đàn USV** | Bigung / Poniard |
| G7 | `USV-KR Combat` | Xuồng không người lái chiến đấu (gắn bệ rocket dẫn đường / cảm tử) | Armed combat USV |
| G7 | `LPH-UCAV` | Drone tấn công/trinh sát triển khai từ tàu đổ bộ/LPH | Naval UCAV concept |
| G8 | `MASS-KR` | Bệ phóng mồi bẫy Chaff / IR / Đa phổ | KDAGAIE / MASS class |
| G8 | `SLQ-200K EW` | Hệ thống EW & gây nhiễu chủ động trên tàu | Sonata EW |
| G8 | `TACM` | Hệ thống mồi bẫy âm thanh phản ngư lôi | TACM |
| G9 | `K-AShM Coastal` | Gói chi viện bờ: loạt tên lửa chống hạm tầm ~180–300 km | Coastal Haeseong |
| G9 | `K-Ballistic Coastal` | Gói chi viện bờ: loạt đạn đạo chính xác cao | Coastal Hyunmoo |
| G9 | `MPA-8 Recon` | Gói chi viện trinh sát: tuần tra săn ngầm | P-8A Poseidon (ROKN) |

---

### Phe 8 — Voi (Ấn Độ)
*Điểm mạnh lõi:* Kho vũ khí lai Đông–Tây, tên lửa hành trình siêu thanh Mach 3 dày đặc trên khu trục & máy bay, **ASROC siêu tầm xa (~600 km)**.

| Nhóm | Mã dùng trong Game (An toàn IP) | Thông số định tính & Vai trò mô phỏng (Tầm / Tốc độ / Đầu dò / VLS) | Tham chiếu OSINT *(nội bộ — không đưa vào UI)* |
| :--- | :--- | :--- | :--- |
| G1 | `PJ-10 / PJ-10 ER` | Tầm xa (~290–800 km) / **Siêu thanh Mach 2.8–3.0** / Đầu đạn nặng / VLS `1.0` | BrahMos / BrahMos-ER |
| G1 | `PJ-10 NG` | Tầm xa (~300+ km) / Siêu thanh **nhẹ gọn hơn, giảm RCS** *(cận tương lai)* | BrahMos-NG |
| G1 | `LR-AShM-IN` | Tầm rất xa (**~1,000–1,500 km**) / **Siêu vượt âm / ASBM** *(cận tương lai)* | LRAShM hypersonic |
| G1 | `3M54E` | Tầm xa (~220–300 km) / 2 pha: cận âm + lao cuối siêu thanh / SSN & tàu gốc Nga | Klub-S / Klub-N |
| G1 | `NASM-MR` | Tầm trung (~150–250 km) / Cận âm bám biển nội địa | NASM-MR |
| G2 | `LR-SAM-IN` | Tầm xa (~70–100+ km) / Siêu thanh / Phối hợp radar mảng pha 4 mặt | Barak-8 / LR-SAM |
| G2 | `ER-SAM-IN` | Tầm rất xa (~150 km) / Đánh chặn mục tiêu cao & tên lửa *(cận tương lai)* | Extended Range LR-SAM |
| G2 | `VL-SRSAM-IN` | Tầm trung–gần (~40–50 km) / **Có thể đóng cụm mật độ cao (Quad-pack ứng viên)** | VL-SRSAM |
| G2 | `9M317ME` | Tầm trung (~50 km) / VLS trên khinh hạm lai Nga | Shtil-1 |
| G3 | `AK-630M` | Tầm rất gần (<2–4 km) / Pháo 30mm 6 nòng / CIWS | AK-630M |
| G3 | `DEW-IN 30kW` | Tầm gần (~3 km) / **Laser phòng thủ** (`dwell_time_s`) *(cận tương lai)* | DRDO Naval DEW |
| G4 | `76/62 SR` | Pháo đa năng 76mm bắn nhanh (trên tàu mặt nước chủ lực) | 76/62 SR |
| G4 | `100mm A-190E` | Pháo 100mm trên khinh hạm gốc Nga | A-190E |
| G4 | `30mm RWS` | Pháo tự động 30mm chống USV/UAV | CRN-91 / 30mm RWS |
| G5 | `533mm HWT-IN` | Ngư lôi hạng nặng 533mm nội địa / Tầm ~40 km | Varunastra |
| G5 | `533mm HWT-Sub` | Ngư lôi hạng nặng cho SSK/SSN / Dây dẫn + thủy âm | Torpedo suite (Scorpene/SSN) |
| G5 | `TAL-324` | Ngư lôi nhẹ 324mm săn ngầm | Shyena |
| G5 | `ASROC-LR-IN` | Tên lửa mang ngư lôi **siêu tầm xa (~600 km!)** — độc đáo bậc nhất cho ASW tầm xa | SMART torpedo system |
| G5 | `RBU-6000` | Bệ phóng bom phản lực săn ngầm/chống ngư lôi tầm gần | RBU-6000 |
| G6 | `BVRAAM-Ramjet` | BVR AAM (~180–200 km) / Ramjet *(trên tiêm kích hạm mới)* | Meteor |
| G6 | `AAM-IN-BVR` | BVR AAM (~110–160 km) / ARH nội địa | Astra Mk1/Mk2 |
| G6 | `WVR-IR-IN` | WVR AAM (~25 km) / IIR | R-73 / ASRAAM |
| G6 | `ARM-IN-Sup` | Tên lửa **chống bức xạ siêu thanh (Mach 3.5)** / Diệt radar AESA tàu | Rudram-1 |
| G6 | `PJ-10A` | AShM **siêu thanh Mach 3** phóng từ máy bay (~300–400 km) | BrahMos-A |
| G6 | `NASM-SR` | Tên lửa chống hạm nhẹ cho trực thăng (~55 km) / Diệt tàu nhỏ & USV | NASM-SR |
| G7 | `USV-IN` | Xuồng không người lái trinh sát/tuần tra & vũ trang nhẹ | Autonomous surface boat |
| G7 | `HALE-ISR-IN` | UAV trinh sát biển tầm cực xa / Mở mắt CEC & phát hiện tàu ngầm | SeaGuardian-class MALE/HALE |
| G8 | `Chaff / IR-IN` | Phóng mồi bẫy Chaff / IR / Phản ứng nhanh | Kavach |
| G8 | `EW-Suite-IN` | Hệ thống EW & gây nhiễu DRFM nội địa | Shakti EW |
| G8 | `ATDS-IN` | Mồi bẫy âm thanh kéo theo phản ngư lôi | Maareech |
| G9 | `PJ-10 Coastal` | Gói chi viện bờ: loạt tên lửa siêu thanh Mach 3 | Coastal BrahMos |
| G9 | `LR-AShM-IN Coastal` | Gói chi viện bờ: loạt siêu vượt âm chống hạm tầm xa | Coastal LRAShM |
| G9 | `MPA-8I Recon` | Gói chi viện trinh sát: tuần tra biển tầm xa săn ngầm Ấn Độ Dương | P-8I Neptune |

---

## 3. Ma trận So sánh Đặc sản & Điểm yếu giữa 8 Phe (Để thiết kế Test Suite)

| Phe | "Đặc sản" Vũ khí cần kiểm chứng trong Simulator | Khoảng trống chiến thuật cần cân bằng |
| :--- | :--- | :--- |
| **Đại Bàng (Mỹ)** | `CEC` + `RIM-174` + `AGM-158C` tàng hình + `AIM-174B` + `Mk 5 HEL` | Chi phí đơn vị cao; thiếu SSK AIP phục kích vùng nông |
| **Rồng (Trung Quốc)** | `YJ-21` (ASBM) + `YJ-18` (2 pha) + `DF-21D/26B Coastal` + bầy đàn UAV | Cảm biến/trực thăng ASW biển sâu ít lợi thế hơn Mỹ/Nhật |
| **Gấu Trắng (Nga)** | `3M22` (scramjet) + `VA-111` (200kt) + `M-15` (hard-kill chống ngư lôi) | Thiếu tàu sân bay/AEW&C và mạng SAM đa tầng đồng đều |
| **Sư Tử (Bắc Âu)** | `DM2A4` (SSK cực êm) + `533mm HWT-UK` (80kt) + `VL-MRSAM-26` (Quad-pack lạnh) + `Tp 47` | Mật độ ống VLS mỗi tàu ít hơn Mỹ/Trung/Hàn |
| **Điểu Sư / Bò Tót (Địa Trung Hải)** | `76/62 Guided-CIWS` (8 km!) + `127/64` (80 km!) + `SAM-30 B1NT` + `Broadband Jammer` 360° | Thiếu tên lửa chống hạm siêu thanh/siêu vượt âm tầm cực xa |
| **Hạc Đầu Đỏ (Nhật)** | `Type 12 Mod` (1,000+ km tàng hình) + `Railgun-JP 40mm` + `ASM-3A` (Ramjet) + `MPA-P1` | Không có SSN; thiên về đánh chặn/phòng thủ |
| **Hổ (Hàn Quốc)** | Mật độ VLS cực dày + `K-SLBM-4` (SSK AIP có VLS!) + `2.75in Guided Rocket` (diệt USV rẻ) | Chưa có CVN hoàn chỉnh và SSN |
| **Voi (Ấn Độ)** | `PJ-10 ER` (Mach 3 dày đặc) + `ASROC-LR-IN` (**600 km!**) + `ARM-IN-Sup` | Cảm biến lai nhiều chuẩn, mạng CEC chưa đồng nhất |

---

## 4. Khuyến nghị Tinh gọn (Pruning Guide) cho Vòng Mô phỏng Đầu tiên

Tổng danh sách trên có khoảng ~240 mục (30 mục/phe) — **không nên nạp toàn bộ ngay ở Mốc 1–2** vì sẽ khó đọc log và chậm cân bằng. Khuyến nghị đi theo 2 bước:

1. **Vòng 1 (Baseline Core — ~10–12 vũ khí/phe, tổng ~90 mục):**
   - Gộp các biến thể gần giống nhau (ví dụ `RGM-84L` và `RGM-184A`, hoặc `YJ-12` và `YJ-18` chọn 1 đại diện trước; tạm hoãn vũ khí cận tương lai như `Railgun`, `CPS-HGB`, `FC/ASW` sang Vòng 2).
   - Mỗi phe giữ đúng **1 vũ khí đại diện cho mỗi ô vai trò**: 1 AShM chủ lực, 1 AShM tầm xa/đặc sản, 1 SAM tầm xa, 1 SAM Quad-pack, 1 CIWS/Point Defense, 1 Pháo chính/RWS, 1 Ngư lôi nặng, 1 Ngư lôi nhẹ/ASROC, 1 AAM/ARM (nếu có máy bay), 1 Decoy/EW, 1–2 gói Coastal Support.
2. **Vòng 2 (Expansion & Future Tech):**
   - Nạp thêm các biến thể cận tương lai (`CPS-HGB`, `YJ-21`, `3M22`, `Railgun-JP`, `HEL/HPM`, `ASROC-LR-IN`, `K-SLBM-4`, `XLUUV`) để đo **độ lệch cân bằng do công nghệ nhảy vọt (leapfrog)** gây ra và định lại `point_cost` riêng cho từng món.

*(Tất cả thông số tầm bắn, tốc độ và cơ chế trong tài liệu này là ước lượng OSINT phục vụ thiết kế mô phỏng game — sẽ được số hóa chuẩn đơn vị SI khi chuyển sang `weapons.json`.)*
