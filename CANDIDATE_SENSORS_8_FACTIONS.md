# Danh sách Cảm biến & C4ISR Ứng viên cho 8 Phe Hải quân (SeaCombat Simulator)

> **Mục đích:** Tổng hợp các hệ thống Radar, ESM, IRST, Sonar (thân tàu / kéo / trực thăng / tàu ngầm) và năng lực mạng C4ISR / CEC / Vệ tinh cho **8 nước / khối hải quân**, phục vụ xây dựng `sensors.json` trong `SeaCombat.SimCore`.  
> **Quy ước IP (An toàn pháp lý):** Cột **"Mã dùng trong Game"** chỉ dùng mã định danh quân sự chính thức (`AN/...`, `Type ...`, `OPY/OQQ/...`, `5P-/MGK-...`, `SPS-/SQS-...`) hoặc mã vai trò trung tính — **tuyệt đối tránh tên thương mại của nhà thầu** (như *SMART-L*, *APAR*, *Sampson*, *Artisan*, *Herakles*, *Sea Fire*, *Kronos*, *MF-STAR*, *CAPTAS*). Cột **"Tham chiếu OSINT"** chỉ dùng để đối chiếu nội bộ.  
> **Liên kết phương tiện:** Tên các lớp tàu/máy bay khớp trực tiếp với [CANDIDATE_PLATFORMS_8_FACTIONS.md](CANDIDATE_PLATFORMS_8_FACTIONS.md).

---

## 1. Quy chuẩn 9 Nhóm Cảm biến & C4ISR (`sensors.json`)

| Mã nhóm | Tên nhóm | Chủ động? (`is_active`) | Vai trò cốt lõi trong Simulator |
| :--- | :--- | :---: | :--- |
| **R1** | **Long-Range / Dual-Band AESA** | `true` | Radar mảng pha 4 mặt cỡ lớn trên DDG/BMD; nhiều `fire_control_channels`, phát hiện xa nhưng dễ bị ESM địch bắt sớm. |
| **R2** | **Multi-Function / 3D Radar** | `true` | Radar đa năng tầm trung trên Frigate/Corvette/LHD; nhỏ gọn hơn R1, đủ dẫn bắn SAM tầm trung/Quad-pack. |
| **R3** | **Airborne Radar (AEW&C / Fighter)** | `true` | Radar trên AEW&C, AEW heli, tiêm kích & UAV — **phá đường chân trời radar**, phát hiện tên lửa bay bám biển và mục tiêu tàng hình. |
| **R4** | **Passive ESM / ELINT** | `false` | Bắt tín hiệu radar chủ động địch ở tầm xa gấp `1.5–2.0×` (`Bearing-Only`). **≥2 nút nối mạng** có thể giao hội thành `Coarse Track`. |
| **R5** | **Electro-Optical / IRST** | `false` | **Miễn nhiễm gây nhiễu RF**; rất hiệu quả cự ly gần–trung trước tên lửa siêu thanh/siêu vượt âm nóng và USV/UAV tàng hình. |
| **U1** | **Hull-Mounted Sonar (HMS)** | Tùy chế độ | Sonar thân tàu; bị **suy giảm rất mạnh khi xuyên qua tầng nhiệt (thermocline)**. |
| **U2** | **Towed / Variable-Depth Sonar (VDS/TASS)** | Tùy chế độ | Thả **xuống dưới tầng nhiệt** để săn tàu ngầm êm. Đổi lại **giới hạn tốc độ tàu mẹ (`≤ 18–20 kt`)** khi đang kéo. |
| **U3** | **Airborne ASW (Dipping / Sonobuoy)** | Tùy chế độ | Sonar nhúng trực thăng & mạng phao thủy âm thả từ Heli/MPA/UAV — miễn nhiễm đòn trả đũa bằng ngư lôi. |
| **C1** | **C4ISR / CEC & Satellite ISR** | Off-map | Mạng chia sẻ `Fire-Control Track` tức thì (tàu tắt radar EMCON vẫn bắn được) và chu kỳ quét vệ tinh SAR/EO. |

---

## 2. Danh sách Ứng viên chi tiết theo 8 Phe

### Phe 1 — Đại Bàng Đầu Trắng (Mỹ)
*Điểm mạnh cảm biến:* Hệ sinh thái radar + AEW&C (`E-2D`) + CEC + vệ tinh SAR/EO đồng bộ nhất thế giới.

| Nhóm | Mã dùng trong Game (An toàn IP) | Thông số định tính & Vai trò mô phỏng | Gắn trên Phương tiện | Tham chiếu OSINT *(nội bộ)* |
| :--- | :--- | :--- | :--- | :--- |
| R1 | `AN/SPY-6(V)1` | Dual-band AESA (S+X) cực nhạy / Chống BMD & tên lửa RCS rất nhỏ / `channels` rất cao | `DDG-51 Flt III`, `DDG(X)` | AN/SPY-6(V)1 AMDR |
| R2 | `AN/SPY-6(V)3` | AESA 3 mặt gọn hơn / Đa năng phòng không & mặt nước | `FFG-62`, `LHA-8`, `CVN-78` | AN/SPY-6(V)3 EASR |
| R2 | `AN/SPY-3` | X-band AESA chuyên quét chân trời & tên lửa bám biển | `DDG-1000` | AN/SPY-3 MFR |
| R3 | `AN/APY-9` | **AEW&C UHF băng dài** / Bắt tiêm kích tàng hình & tên lửa bay thấp từ >350+ km | `E-2D` | AN/APY-9 |
| R3 | `AN/APG-81` | Fighter AESA + SAR mặt biển / Tích hợp cảm biến tàng hình | `F-35C`, `F-35B` | AN/APG-81 |
| R4 | `AN/SLQ-32(V)7 ESM` | Bắt phát xạ cực nhạy + phân loại đầu dò nhanh / Ghép gây nhiễu DRFM | `DDG-51`, `FFG-62`, `CVN-78` | SEWIP Block 3 ESM |
| R5 | `EO/IR-US IRST` | Cảm biến hồng ngoại-quang điện phát hiện bám biển, USV & UAV nhỏ | `DDG-51`, `FFG-62`, `F/A-18E/F` | Shipborne EO/IR & IRST21 |
| U1 | `AN/SQS-53C` | HMS công suất lớn, chế độ chủ/bị động tầm xa (khi cùng tầng nước) | `DDG-51 Flt III` | AN/SQS-53C |
| U2 | `AN/SQR-20 / VDS-62` | Mảng kéo + VDS đa chức năng xuyên tầng nhiệt | `DDG-51`, `FFG-62` | MFTA / CAPTAS-4 US |
| U2 | `AN/BQQ-10` | Bộ sonar mảng thân + kéo tối ưu săn ngầm cho SSN | `SSN-774 Blk V`, `SSN-21` | AN/BQQ-10 ARCI |
| U3 | `AN/AQS-22 & Sonobuoy` | Sonar nhúng hiệu suất cao + trường phao thủy âm đa tĩnh | `MH-60R`, `MQ-9B Sea`, `MPA-8` | ALFS + Sonobuoys |
| C1 | `CEC-US Tier 1 + Sat-ISR-US` | **Full CEC toàn diện** + vệ tinh quét chu kỳ nhanh nhất | Toàn biên đội có `has_cec` | US CEC + Commercial/Mil ISR |

---

### Phe 2 — Rồng (Trung Quốc)
*Điểm mạnh cảm biến:* Dual-band AESA công suất cao, radar VHF chống tàng hình, mạng vệ tinh trinh sát dày đặc phục vụ tên lửa siêu vượt âm (`YJ-21` / `DF-21D`).

| Nhóm | Mã dùng trong Game (An toàn IP) | Thông số định tính & Vai trò mô phỏng | Gắn trên Phương tiện | Tham chiếu OSINT *(nội bộ)* |
| :--- | :--- | :--- | :--- | :--- |
| R1 | `Type 346B Dual-Band AESA` | AESA 4 mặt lớn + X-band bổ trợ / Dẫn bắn dày đặc, kháng bão hòa | `Type 055` | Type 346B + X-band |
| R2 | `Type 346A AESA` | AESA 4 mặt tầm xa / Phòng không khu vực chủ lực | `Type 052DL` | Type 346A |
| R1 | `H/LJQ-517 VHF` | **Radar sóng mét (VHF)** tầm rất xa / Cộng điểm phát hiện mục tiêu **tàng hình** | `Type 052DL` *(nâng cấp)* | Type 517M VHF |
| R2 | `S-Band AESA-054B` | AESA xoay hai mặt thế hệ mới cho khinh hạm đa năng | `Type 054B`, `Type 076` | Dual-face S-band AESA |
| R3 | `AEW-UHF-CN` | Radar AEW&C băng dài trên tàu sân bay / Phá đường chân trời | `KJ-600` | KJ-600 AESA |
| R3 | `Fighter-AESA-CN` | Radar mảng pha quét điện tử trên tiêm kích hạm | `J-35`, `J-15T` | Naval fighter AESA |
| R4 | `ESM-726-CN` | Bắt phát xạ radar tàu & tiêm kích địch ở tầm xa | `Type 055`, `Type 052DL`, `Type 054B` | Type 726 ESM |
| R5 | `IRST-CN` | Quang điện–hồng ngoại chống tên lửa bám biển & drone nhỏ | `Type 055`, `Type 054B`, `J-35` | Shipborne/Air IRST |
| U1 | `SJD-9 / HMS-CN` | HMS thế hệ mới trên khu trục & khinh hạm | `Type 055`, `Type 052DL`, `Type 054B` | SJD-9 / MGK-class |
| U2 | `SJG-311 VDS/TASS` | **Sonar kéo + VDS độ sâu biến thiên** chuyên săn ngầm vùng nông & xa bờ | `Type 056A`, `Type 054B`, `Type 055` | SJG-206 / SJG-311 |
| U2 | `SQC-2 Sub Sonar` | Bộ sonar mảng thân + sườn + kéo trên SSK AIP & SSN mới | `Type 039C`, `Type 093B/095` | Modern Chinese sub sonar |
| U3 | `Dipping-Z20F & Sonobuoy` | Sonar nhúng + phao thủy âm trên trực thăng & MPA | `Z-20F`, `MPA-KQ200` | Z-20F ASW suite |
| C1 | `CEC-CN Tier 1-2 + Sat-ISR-CN` | **Mạng dẫn bắn tầm xa mạnh**, vệ tinh SAR/EO dày đặc quanh bờ | `Type 055/052DL`, `KJ-600`, `WZ-7` | Integrated Kill Web + Sat |

---

### Phe 3 — Gấu Trắng (Nga)
*Điểm mạnh cảm biến:* Sonar tàu ngầm (`885M` / `636.3`) rất nguy hiểm và trinh sát radar tầm thấp mạnh trên tàu nhỏ; yếu ở AEW&C cánh bằng và mạng CEC đồng nhất.

| Nhóm | Mã dùng trong Game (An toàn IP) | Thông số định tính & Vai trò mô phỏng | Gắn trên Phương tiện | Tham chiếu OSINT *(nội bộ)* |
| :--- | :--- | :--- | :--- | :--- |
| R1 | `5P-20K 4-Face AESA` | Radar mảng pha 4 mặt thế hệ mới dẫn bắn `9M96` & `9M100` | `Project 22350 / 22350M` | Poliment 5P-20K |
| R2 | `5P-27 / MFR-20385` | Radar 3D/AESA gọn nhẹ tích hợp cột buồm tàng hình | `Project 20380 / 20385` | Furke / Zaslon |
| R1 | `LR-Search-11442M` | Radar tìm kiếm tầm cực xa trên tuần dương/khu trục hạt nhân lớn | `Project 11442M` | Fregat/Flagship search |
| R3 | `E-801 AEW Heli Radar` | Radar quay dưới bụng trực thăng / Tầm ngắn–trung hơn cánh bằng | `Ka-31` | E-801E Oko |
| R3 | `Fighter-Radar-RU` | Radar đa năng không–không & quét biển | `MiG-29KR` *(tùy chọn bờ)* | Zhuk-ME/AE |
| R4 | `TK-25E ESM` | Bắt phát xạ điện tử & chỉ thị mục tiêu thụ động | `22350`, `20385`, `11442M` | TK-25E |
| R5 | `IRST-RU` | Cảm biến quang điện tầm gần chống USV/UAV & tên lửa bay thấp | `22350`, `20385`, `Ka-52K` | Shipborne EO/IRST |
| U1 | `MGK-335EM` | Sonar thân tàu công suất cao trên chiến hạm mặt nước | `22350`, `1155M`, `11442M` | Zarya / MGK-335 |
| U2 | `VDS-RU Towed` | Sonar kéo/thả sâu xuyên tầng nhiệt | `22350`, `20385`, `1155M` | Minotaur-M / VDS |
| U2 | `MGK-600 Sub Sonar` | **Bộ sonar cầu lớn cực nhạy** trên tàu ngầm hạt nhân tấn công | `Project 885M` | Irtysh-Amfora |
| U2 | `MGK-400E Sub Sonar` | Bộ sonar thụ động tốt cho SSK phục kích vùng nông | `Project 636.3 / 677` | MGK-400E Rubikon |
| U3 | `VGS-3 Dipping Sonar` | Sonar nhúng & phao thủy âm trên trực thăng ASW | `Ka-27M`, `MPA-Il38N` | Ros-V / VGS-3 |
| C1 | `Fleet-Link-RU Tier 2-3 + Sat-ISR-RU` | Liên kết dữ liệu cục bộ, chu kỳ vệ tinh thưa hơn Mỹ/Trung | Các tàu chủ lực & `885M` | Local fleet datalink |

---

### Phe 4 — Sư Tử (Bắc Âu / Biển Bắc: Anh – Đức – Hà Lan – Thụy Điển – Na Uy)
*Điểm mạnh cảm biến:* Chuẩn mực **ASW** hàng đầu thế giới (`Type 2087`, `Type 2076`, sonar AIP `212CD`), radar 4 mặt sắc nét nhưng thiếu AEW&C cánh bằng.

| Nhóm | Mã dùng trong Game (An toàn IP) | Thông số định tính & Vai trò mô phỏng | Gắn trên Phương tiện | Tham chiếu OSINT *(nội bộ)* |
| :--- | :--- | :--- | :--- | :--- |
| R1 | `Type 1045 S-Band AESA` | AESA 2 mặt quay tốc độ cao, kháng nhiễu mạnh | `Type 45` | Type 1045 |
| R1 | `L-Band Volume Radar-EU` | Radar băng L tầm cực xa (**~400+ km**) bắt tên lửa cao tầng & tàng hình | `Type 45`, `F124 / LCF` | Long-range L-band AESA |
| R2 | `X-Band 4-Face AESA-EU` | Radar dẫn bắn 4 mặt chính xác cao cho `RIM-66M` / `RIM-162` | `F124 / LCF`, `F126` | 4-face X-band AESA |
| R2 | `Type 997 3D Radar` | Radar 3D nhỏ gọn cho hộ vệ chống ngầm & tuần tra | `Type 26`, `Type 31` | Type 997 |
| R2 | `C-Band Stealth Radar-SE` | Radar tàng hình cho corvette vùng eo biển | `YS-2000` | Giraffe-class naval |
| R3 | `AEW-Heli-Radar-UK` | Radar cảnh báo sớm gắn trên trực thăng hạm `CVF-08` | `AW101-AEW` | Crowsnest AEW |
| R3 | `AN/APG-81` | Fighter AESA tàng hình chia sẻ dữ liệu | `F-35B` | AN/APG-81 |
| R4 | `ESM-North` | Bắt phát xạ cực nhạy tích hợp cột buồm tàng hình | `Type 26`, `Type 45`, `F124`, `YS-2000` | NATO naval ESM |
| R5 | `IRST-Gate-EU` | **Quang điện–IRST quét 360°** cực mạnh trước mục tiêu bay bám biển & USV | `F124 / LCF`, `Type 26` | Gatekeeper-class IRST |
| U1 | `Type 2150 HMS` | HMS độ phân giải cao thế hệ mới trên khinh hạm ASW | `Type 26`, `F126` | Type 2150 |
| U2 | **`Type 2087 VDS/TASS`** | **Chuẩn vàng ASW thế giới** — sonar kéo chủ/bị động tần số thấp xuyên tầng nhiệt cực xa | `Type 26` | Type 2087 |
| U2 | `Type 2076 Sub Sonar` | Bộ sonar tổng hợp mạnh nhất cho SSN châu Âu | `SSN-Astute` | Type 2076 |
| U2 | `Sub-Sonar-212CD` | Bộ sonar thụ động siêu nhạy tối ưu cho SSK AIP phục kích | `Type 212CD`, `A26` | CSU/Atlas-class sub sonar |
| U3 | `Dipping-AW101 & Sonobuoy` | Sonar nhúng công suất lớn + phao thủy âm | `AW101 ASW`, `NH90`, `MPA-8` | FLASH-class dipping |
| C1 | `NATO-Link-North Tier 1-2 + Sat-ISR-EU` | Chia sẻ track liên quân nhanh (Link 16/CEC chuẩn mới) | Toàn biên đội chủ lực | Link 16/22 + Allied Sat |

---

### Phe 5 — Bò Tót / Điểu Sư (Tây Âu – Địa Trung Hải: Pháp – Ý – Tây Ban Nha)
*Điểm mạnh cảm biến:* Radar mảng pha số 4 mặt (`FDI`), sonar kéo tần số thấp hàng đầu Địa Trung Hải & có `E-2D` trên `CVN-91`.

| Nhóm | Mã dùng trong Game (An toàn IP) | Thông số định tính & Vai trò mô phỏng | Gắn trên Phương tiện | Tham chiếu OSINT *(nội bộ)* |
| :--- | :--- | :--- | :--- | :--- |
| R1 | `C-Band Dual-AESA-IT` | Radar băng kép AESA (C+X) chống bão hòa & BMD | `Horizon-MLU / DDX-IT`, `FREMM-EVO` | Dual-band AESA IT |
| R1 | `S-Band Digital AESA-FR` | **AESA kỹ thuật số hoàn toàn 4 mặt** — tốc độ bám mục tiêu mới cực nhanh | `FDI` | Digital 4-face AESA FR |
| R1 | `AN/SPY-7(V)2` | Radar AESA tầm xa trên khinh hạm Tây Ban Nha | `F-110` | AN/SPY-7(V)2 |
| R2 | `S-Band 3D MFR-FR` | Radar 3D đa năng nhỏ gọn trên khinh hạm/corvette | `FREMM`, `EPC-Corvette` | S-band 3D MFR |
| R3 | `AN/APY-9` | **AEW&C UHF băng dài** cất cánh từ `CVN-91 / PANG` | `E-2D` | AN/APY-9 (FR) |
| R3 | `Fighter-AESA-FR` | Radar mảng pha quét điện tử trên tiêm kích hạm | `Rafale M` | RBE2-AA |
| R4 | `ESM-Med` | Bắt phát xạ radar đa phổ tích hợp trên cột buồm tàng hình | `FDI`, `FREMM`, `DDX-IT` | European naval ESM |
| R5 | `IRST-Med` | Hệ thống quang điện–hồng ngoại theo dõi đa mục tiêu tầm thấp | `CVN-91`, `FDI`, `Rafale M` | EOMS / OSF-class |
| U1 | `HMS-Med-4110` | Sonar thân tàu tối ưu vùng biển mặn/phân tầng phức tạp | `FREMM`, `FDI`, `F-110` | UMS-4110 class |
| U2 | `VDS/TASS-Med-4` | **Sonar kéo/VDS tần số thấp top đầu thế giới** (đồng chuẩn `Type 2087`) | `FREMM`, `FDI`, `F-110` | Low-freq VDS class |
| U2 | `Sub-Sonar-Suffren` | Bộ sonar tổng hợp cho SSN gọn nhẹ | `SSN-Suffren` | Barracuda sonar suite |
| U2 | `Sub-Sonar-AIP-Med` | Bộ sonar thụ động độ nhạy cao cho SSK AIP | `S-80 Plus / U212NFS` | AIP sub sonar suite |
| U3 | `Dipping-NH90 & Sonobuoy` | Sonar nhúng tần số thấp + phao thủy âm | `NH90 NFH`, `MPA-ATL2` | FLASH-class dipping |
| C1 | `CEC-Med Tier 1-2 + Sat-ISR-EU` | Datalink liên kết chặt giữa tàu, trực thăng & `E-2D` | Toàn biên đội chủ lực | Allied CEC/Link + EU Sat |

---

### Phe 6 — Hạc Đầu Đỏ (Nhật Bản)
*Điểm mạnh cảm biến:* Hàng đầu thế giới về **cảm biến BMD (`AN/SPY-7`)** và **chống ngầm thụ động (`ZQQ-8`, `OQQ-25`, `HQS-104`)**.

| Nhóm | Mã dùng trong Game (An toàn IP) | Thông số định tính & Vai trò mô phỏng | Gắn trên Phương tiện | Tham chiếu OSINT *(nội bộ)* |
| :--- | :--- | :--- | :--- | :--- |
| R1 | `AN/SPY-7(V)1` | **AESA GaN cực nhạy chuyên BMD & tên lửa siêu vượt âm** | `ASEV-2027` | AN/SPY-7(V)1 |
| R1 | `AN/SPY-1D(V)` | Radar 4 mặt công suất cao trên khu trục hạm | `DDG-179` | AN/SPY-1D(V) |
| R2 | `OPY-2 X-Band AESA` | AESA đa năng 4 mặt tàng hình tích hợp gọn trên `FFM` | `FFM-1 / New FFM` | OPY-2 |
| R2 | `OPY-1 Dual-Band AESA` | Radar băng kép nội địa (C+X) chống bám biển | `DD-119` | OPY-1 |
| R3 | `AN/APY-9` | **AEW&C UHF** *(cất cánh từ bờ)* — mở tầm phát hiện toàn khu vực | `E-2D-JP` *(tùy chọn bờ)* | AN/APY-9 (JASDF) |
| R3 | `AN/APG-81` | Fighter AESA tàng hình trên `DDH-183 Mod` | `F-35B` | AN/APG-81 |
| R4 | `NOLQ-3D ESM` | ESM nội địa cực nhạy tích hợp bộ gây nhiễu DRFM | `DDG-179`, `DD-119`, `FFM-1` | NOLQ-3D / 3E |
| R5 | `IRST-JP` | Quang điện–hồng ngoại chống tên lửa bám biển | `DDG-179`, `DD-119`, `FFM-1` | OAX-3 / IRST |
| U1 | `OQQ-24 HMS` | Sonar thân tàu nội địa chuyên phát hiện ngầm vùng sâu | `DD-119`, `DDG-179` | OQQ-24 |
| U2 | `OQQ-25 VDS/TASS` | **Sonar kéo/VDS đa tĩnh nội địa** xuyên tầng nhiệt rất mạnh | `DD-119`, `FFM-1` | OQQ-25 |
| U2 | **`ZQQ-8 Sub Sonar`** | **Bộ sonar thụ động cực êm & nhạy** trên SSK pin Li-ion | `SS-513` | ZQQ-8 |
| U3 | `HQS-104 Multistatic` | Sonar nhúng **đa tĩnh thế hệ mới** phát hiện tàu ngầm cực êm | `SH-60L`, `MPA-P1` | HQS-104 |
| C1 | `CEC-JP Tier 1 + Sat-ISR-JP` | **Full CEC** liên kết Mỹ–Nhật + chùm vệ tinh trinh sát biển | `DDG-179`, `ASEV-2027`, `E-2D-JP` | JP CEC + Sat ISR |

---

### Phe 7 — Hổ (Hàn Quốc)
*Điểm mạnh cảm biến:* Tích hợp song song chuẩn radar Mỹ (`AN/SPY-1D(V)`) lẫn cột buồm AESA 4 mặt nội địa (`KDDX`, `FFX-III`).

| Nhóm | Mã dùng trong Game (An toàn IP) | Thông số định tính & Vai trò mô phỏng | Gắn trên Phương tiện | Tham chiếu OSINT *(nội bộ)* |
| :--- | :--- | :--- | :--- | :--- |
| R1 | `AN/SPY-1D(V)` | Radar mảng pha 4 mặt phòng không/BMD tầm xa | `KDX-III B2` | AN/SPY-1D(V) |
| R1 | `MFR-K Dual-Band AESA` | Radar băng kép nội địa (S+X) gắn cột buồm tàng hình | `KDDX` | KDDX I-Mast AESA |
| R2 | `SPS-550K / MFR-FFX3` | Radar 4 mặt AESA gọn cho khinh hạm ven bờ | `FFX-III` | SPS-550K / FFX-III MFR |
| R3 | `AEW-Radar-737` | Radar AEW&C băng L *(cất cánh từ bờ)* | `AEW-737` *(tùy chọn bờ)* | MESA-class AEW |
| R3 | `AESA-KF21` | Radar AESA trên tiêm kích nội địa | `KF-21N` *(cận tương lai/bờ)* | KF-21 AESA |
| R4 | `SLQ-200K ESM` | Bắt phát xạ điện tử tích hợp gây nhiễu chủ động | `KDX-III B2`, `KDDX`, `FFX-III` | Sonata SLQ-200K |
| R5 | `IRST-KR` | Quang điện–hồng ngoại chống USV & drone bầy đàn | `KDDX`, `FFX-III`, `CIWS-II` | Naval IRST |
| U1 | `SQS-240K HMS` | Sonar thân tàu nội địa đa năng | `FFX-III`, `KDX-III B2` | SQS-240K |
| U2 | `SQR-250K TASS` | Sonar kéo tần số thấp xuyên tầng nhiệt | `FFX-III`, `KDDX`, `KDX-III` | SQR-250K |
| U2 | `Sub-Sonar-KSS3` | Bộ sonar mảng thân + sườn + kéo trên SSK AIP có VLS | `KSS-III B2` | KSS-III sonar suite |
| U3 | `AN/AQS-22 / Dipping-KR` | Sonar nhúng & phao thủy âm trên trực thăng ASW | `MH-60R-KR`, `AW159`, `MPA-8` | ALFS / Dipping suite |
| C1 | `CEC-KR Tier 1-2 + Sat-ISR-KR` | Datalink tốc độ cao đồng bộ biên đội & vệ tinh khu vực | `KDX-III B2`, `KDDX`, `FFX-III` | Naval K-C4ISR |

---

### Phe 8 — Voi (Ấn Độ)
*Điểm mạnh cảm biến:* Trang bị radar 4 mặt S-band + băng L tầm xa tốt và máy bay `P-8I` săn ngầm Ấn Độ Dương; *điểm yếu* là lai tạp nhiều nguồn (Nga/Tây/Nội địa) nên độ liền mạch `CEC` chưa cao bằng Mỹ/Nhật.

| Nhóm | Mã dùng trong Game (An toàn IP) | Thông số định tính & Vai trò mô phỏng | Gắn trên Phương tiện | Tham chiếu OSINT *(nội bộ)* |
| :--- | :--- | :--- | :--- | :--- |
| R1 | `S-Band 4-Face AESA-IN` | AESA 4 mặt chủ lực dẫn bắn `LR-SAM-IN` / `ER-SAM-IN` | `Project 15B`, `17A`, `18` | 4-face S-band AESA |
| R1 | `L-Band Volume Radar-IN` | Radar tìm kiếm tầm xa (~350–400 km) cảnh báo sớm | `Project 15B`, `IAC-1` | L-band long-range radar |
| R2 | `MFR-11356` | Radar 3D đa năng dẫn bắn `9M317ME` trên tàu gốc Nga | `Project 11356M` | Fregat-M2EM class |
| R3 | `E-801 AEW Heli Radar` | Radar quay trên trực thăng `Ka-31-IN` | `Ka-31-IN` | E-801E Oko |
| R3 | `Fighter-AESA-IN` | Radar AESA trên tiêm kích hạm mới | `Rafale M-IN` | RBE2-AA |
| R4 | `EW-ESM-IN` | Bắt phát xạ điện tử tích hợp suite EW nội địa | `15B`, `17A`, `18`, `IAC-1` | Shakti ESM |
| R5 | `IRST-IN` | Quang điện–hồng ngoại hỗ trợ phát hiện tầm gần | `15B`, `17A`, `Rafale M-IN` | Naval/Air EO-IRST |
| U1 | `HMS-IN-NG` | Sonar thân tàu nội địa đa chế độ | `Project 15B`, `17A`, `28` | HUMSA-NG |
| U2 | `VDS/TASS-IN` | Sonar kéo/VDS xuyên tầng nhiệt phục vụ `ASROC-LR-IN` | `Project 28`, `17A`, `18` | Low-freq towed array |
| U2 | `Sub-Sonar-P75 / 77` | Bộ sonar thụ động/chủ động cho SSK AIP & SSN mới | `Project 75/75I`, `Project 77` | Sub sonar suite IN |
| U3 | `AN/AQS-22-IN & Sonobuoy` | Sonar nhúng + phao thủy âm trên `MH-60R`, `HALE-ISR`, `P-8I` | `MH-60R-IN`, `HALE-ISR-IN`, `MPA-8I` | ALFS + Sonobuoys |
| C1 | `Fleet-Link-IN Tier 2 (Hybrid)` | **Hạn chế lai ghép:** chia sẻ `Coarse Track` ổn, `CEC` bắn mù chưa đồng nhất | Toàn biên đội *(hệ số độ trễ cao hơn)* | Hybrid fleet datalink |

---

## 3. Quy tắc Toán học Mô phỏng Cảm biến cho `SeaCombat.SimCore`

Để cảm biến hoạt động thực tế, nhanh và dễ cân bằng trong C#:

1. **Phương trình Radar (Đường chân trời + Luật căn bậc 4):**
   $$R_{\text{horizon}} \approx 4.12 \times (\sqrt{h_{\text{sensor}}} + \sqrt{h_{\text{target}}}) \text{ (km)}$$
   $$R_{\text{eff}} = \min\!\left(R_{\text{horizon}}, \; R_{\text{ref}} \times \left(\frac{\text{RCS}_{\text{target}}}{\text{RCS}_{\text{ref}}}\right)^{0.25} \times \text{EW\_Factor}\right)$$
   - *Ngoại lệ băng sóng dài (`VHF` / `UHF`):* giảm hiệu quả tàng hình (cộng hệ số `1.25–1.5×` tầm bắt đối với mục tiêu `RCS Ultra-Low`), nhưng độ phân giải thấp hơn nên thường chỉ xuất `Coarse Track` cho đến khi radar S/X-band khóa bồi.
2. **Lợi thế ESM Thụ động & Giao hội (Triangulation):**
   - Bật radar chủ động (`is_active = true`) khiến ESM địch bắt được ở tầm **`1.5–2.0×` tầm radar** dưới dạng `Bearing-Only`.
   - Khi **≥2 nút ESM có datalink** cùng bắt 1 mục tiêu phát xạ với góc cắt hợp lệ (≥10°), tự động nâng cấp lên `Coarse Track`.
3. **IRST / EO-IR:**
   - Tầm ngắn–trung (10–40 km tùy thời tiết/độ cao), `is_active = false`, **miễn nhiễm gây nhiễu RF**.
   - Cộng điểm phát hiện cho mục tiêu có `ir_signature` cao (tên lửa siêu thanh/siêu vượt âm nóng) và mục tiêu `RCS` thấp (USV/UAV nhỏ).
4. **Sonar, Đường cong Tiếng ồn – Tốc độ & Tầng nhiệt (Thermocline):**
   - Tiếng ồn tàu tăng phi tuyến theo tốc độ (chạy êm `≤ 6–10 kt` giảm mạnh tầm bị phát hiện; chạy nước rút `> 20 kt` tự làm ồn chính mình — giảm độ nhạy sonar của tàu đó).
   - Tia âm thanh **xuyên qua tầng nhiệt (`z = -100 m`)** bị nhân hệ số **`0.25–0.35×` tầm phát hiện**.
   - Dùng `VDS/TASS`, `Dipping Sonar`, hoặc `Sonobuoy` đặt sâu sẽ bỏ qua hệ số suy giảm tầng nhiệt; nhưng tàu đang triển khai `VDS/TASS` bị **giới hạn tốc độ tối đa (`≤ 18–20 kt`)**.
5. **Phân cấp Mạng C4ISR / CEC & Chu kỳ Vệ tinh:**
   - **`Tier 1 (Full CEC)`:** Chia sẻ `Fire-Control Track` tức thì (tàu tắt radar EMCON vẫn khai hỏa SAM/AShM qua mắt UAV/E-2D).
   - **`Tier 2 (Fleet Datalink)`:** Chia sẻ `Coarse Track` toàn biên đội; bắn tầm xa cần cập nhật datalink hoặc đầu dò tự dẫn pha cuối (`ARH/IIR`).
   - **`Tier 3 (Local / Hybrid)`:** Độ trễ cập nhật track cao hơn, khó bắn loạt `Time-on-Target` qua nhiều tàu.
   - **Vệ tinh (`Sat-ISR`):** Quét bản đồ theo chu kỳ cố định (ví dụ `180–420s/lượt` tùy phe) tạo `Coarse Track` tạm thời cho mục tiêu mặt nước kích thước lớn (`RCS ≥ Medium`) — không thấy tàu ngầm lặn sâu.

---

## 4. Ma trận So sánh Cảm biến & C4ISR của 8 Phe

| Phe | Dual-Band / BMD AESA | Radar Chống tàng hình (VHF/UHF) | VDS/TASS (ASW) | Sub Sonar Đỉnh | C4ISR / CEC Tier | Chu kỳ Vệ tinh (Gợi ý) |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: |
| **Đại Bàng (Mỹ)** | `AN/SPY-6(V)1` | `E-2D (UHF)` | `SQR-20/VDS` | `AN/BQQ-10` | **Tier 1 (Full)** | Rất nhanh |
| **Rồng (Trung Quốc)** | `Type 346B` | `H/LJQ-517` + `KJ-600` | `SJG-311` | `SQC-2` | **Tier 1–2** | Rất nhanh (gần bờ) |
| **Gấu Trắng (Nga)** | `5P-20K` | Thấp (chỉ `Ka-31`) | `VDS-RU` | **`MGK-600`** | Tier 2–3 | Trung bình–Chậm |
| **Sư Tử (Bắc Âu)** | `L-Band + X-Band` | `L-Band Volume` | **`Type 2087`** | **`Type 2076` / `212CD`** | Tier 1–2 | Nhanh |
| **Điểu Sư (Địa Trung Hải)** | `C-Band Dual / Digital` | `E-2D (UHF)` | **`VDS/TASS-Med-4`** | `Suffren` | Tier 1–2 | Nhanh |
| **Hạc Đầu Đỏ (Nhật)** | **`AN/SPY-7(V)1`** | `E-2D-JP (bờ)` | **`OQQ-25`** | **`ZQQ-8`** | **Tier 1 (Full)** | Nhanh |
| **Hổ (Hàn Quốc)** | `MFR-K / SPY-1D(V)` | `AEW-737 (bờ)` | `SQR-250K` | `Sub-Sonar-KSS3` | Tier 1–2 | Trung bình–Nhanh |
| **Voi (Ấn Độ)** | `S-Band 4-Face` | `L-Band Volume` | `VDS/TASS-IN` | `P75 / 77` | **Tier 2 (Hybrid)** | Trung bình |

---

## 5. Hướng dẫn Tinh gọn cho Vòng 1 (`sensors.json`)

Toàn bộ danh sách trên có khoảng ~100 mục. Ở **Vòng 1**, mỗi phe chỉ cần nạp **6 hồ sơ cảm biến cốt lõi (~48 mục tổng cộng)** để cân bằng nhanh:
1. `1 Radar tàu chủ lực` (AESA trên DDG/Frigate).
2. `1 ESM + 1 IRST` (phát hiện thụ động & miễn nhiễm gây nhiễu).
3. `1 Hull Sonar (HMS)`.
4. `1 Towed/VDS Sonar` (ASW xuyên tầng nhiệt).
5. `1 Submarine Sonar` (SSK/SSN).
6. `1 Airborne Sensor` (Radar/AEW hoặc Dipping Sonar trực thăng).

Các radar chuyên biệt phụ (như `H/LJQ-517`, `AN/SPY-7`, `L-Band Volume`, `AEW&C UHF`) và chu kỳ vệ tinh khác nhau giữa 8 phe sẽ được bật đầy đủ ở **Vòng 2** để đo chỉ số `Marginal Win-Rate Impact` của từng hệ thống trinh sát.

*(Toàn bộ thông số cảm biến là ước lượng OSINT phục vụ mô phỏng game, sẽ được chuẩn hóa theo đơn vị SI trong `sensors.json`.)*
