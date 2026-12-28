# Yêu cầu Kỹ thuật: Trình Giả lập Hải chiến Hiện đại (Headless Naval Combat & Balancing Simulator)

> **Trạng thái:** Bản nháp v1.3 (Đã dựng xong Prototype Headless Mốc 1–2 + Viewer HTML5 — Đang quan sát hiệu suất OSINT thô)  
> **Dự án:** `SeaCombat`  
> **Bối cảnh:** Hải chiến hiện đại & cận tương lai (~2015–2035)  
> **Tech Stack đã chốt:** `C# (.NET)` Class Library thuần + **Godot** *(máy đã cài sẵn Godot)* + HTML5 Canvas Replay Viewer  
> **Phạm vi Phe phái mô phỏng:** 8 nước / khối hải quân  
> **Đặc tả Toán học & Schema chuẩn:** [SIM_MATH_AND_SCHEMA_SPEC.md](SIM_MATH_AND_SCHEMA_SPEC.md)

---

## 1. Mục tiêu & Bối cảnh Dự án

Xây dựng một trình mô phỏng trận chiến **không đồ họa màu mè, không animation, không thao tác thủ công** (chỉ chạy AI behavior với dữ liệu khí tài nạp từ file ngoài) nhằm:

1. **Giải quyết bài toán lệch hạng cân do giá thật:** Giá tiền ngoài đời bị méo bởi chi phí nhân công từng nước, chi phí R&D chia trên số lượng đóng ít, và các yếu tố phi-chiến-đấu (hành trình dài ngày, sinh hoạt thủy thủ đoàn, ngoại giao). Simulator sẽ tính toán **giá điểm cân bằng thực chiến (`point_cost`)** dựa trên hiệu suất chiến đấu mô phỏng.
2. **Kiểm chứng cơ chế cốt lõi (Core Gameplay Validation):** Đảm bảo các yếu tố khắc chế hiện đại hoạt động đúng thực tế (đường chân trời radar, tầng nhiệt sonar, bài toán kho đạn VLS, bầy đàn USV/UAV vs Laser/Quad-pack, Kill Web/CEC).
3. **Tái sử dụng làm lõi (Core Engine):** Thiết kế tách biệt hoàn toàn khỏi đồ họa để sau này có thể bọc lớp hiển thị 3D + UI (Unity/Godot/Unreal) lên trên mà không phải viết lại logic chiến đấu.

---

## 2. Quy ước Đặt tên & An toàn Tài sản trí tuệ (IP Hygiene)

- **Mã định danh khí tài:**
  - **Ưu tiên dùng:** Mã định danh chính thức của quân đội/chính phủ (Mỹ: MDS `RGM-84`, `RIM-174`, `DDG-51`, `DDG-1000`, JETDS `AN/SPY-6`, `AN/SQQ-89`, `Mk 41 VLS`; Nga: `Project 22350`, `3M22`, `3M54`, `9M96`; Châu Á/Anh: `Type 055`, `Type 052D`, `Type 26`, `YJ-18`, `YJ-21`, `Type 12`...).
  - **Tránh tuyệt đối:** Tên thương mại do tập đoàn quốc phòng đăng ký (ví dụ *Tomahawk*, *Harpoon*, *Phalanx*, *Aegis*, *Exocet*, *SMART-L*, *APAR*, *Herakles*, *Sampson*, *Artisan*, *Sea Fire*, *Aster*, *CAMM*, *NSM*, *BrahMos*), tên và logo nhà thầu (*Lockheed Martin, Boeing, Raytheon/RTX, MBDA, Thales, BAE Systems...*).
  - **Xử lý khí tài thiếu mã nhà nước rõ ràng:** Dùng mã mô tả vai trò chung (ví dụ `S-Band AESA Radar`, `Long-Range SAM`, `Medium-Range AShM`).
  - **Khí tài tương lai giả tưởng:** Tự đặt mã theo đúng ngữ pháp định danh quân sự (ví dụ `RGM-210`, `RIM-192`, `AN/SPY-12`, `Mk 75 HEL`, `Project 24500`, `Type 058`) và kiểm tra tránh trùng nhãn hiệu/sản phẩm thương mại; tuyệt đối không sao chép 1:1 concept 3D thương mại của hãng tư nhân.
- **Tên phe phái (Faction Naming):** Sử dụng **động vật biểu tượng** thay cho tên quốc gia thật để giảm nhạy cảm địa chính trị/kiểm duyệt và tạo bộ nhận diện sắc nét (ví dụ *Hải quân Đại Bàng*, *Hải quân Rồng*, *Hải quân Gấu Trắng*...).
- **Thông số & Khả năng sửa đổi:**
  - Chỉ sử dụng dữ liệu nguồn mở (OSINT) kèm ghi chú rằng mọi thông số là *ước lượng phục vụ mô phỏng*.
  - Tách 100% tên gọi, mô tả và thông số ra file dữ liệu ngoài (JSON/YAML) — không hardcode — để dễ vá lỗi (patch) và hỗ trợ cộng đồng mod.

---

## 3. Phạm vi Domain, Cây Công nghệ & Hệ thống Phe phái

### 3.1. Phân chia Domain

- **3 Domain vật lý điều khiển trực tiếp (Playable):**
  1. **Surface (Mặt nước):** USV, Corvette, Frigate, Destroyer (DDG), LHD/Drone Carrier/CVN *(tùy chọn AOE nếu có chế độ chiến dịch)*.
  2. **Subsurface (Dưới mặt nước):** SSK (Điện–Diesel / AIP / Pin Li-ion), SSN (Hạt nhân tấn công đa năng), UUV/XLUUV.
  3. **Air (Không quân Hải quân & Drone):** Trực thăng hạm (ASW/ASuW), UAV trinh sát (ISR/MALE), OWA-UAV / Drone cảm tử, MPA & AEW&C, Tiêm kích hạm & máy bay EW.
- **1 Domain chi viện (Không phải unit điều khiển trực tiếp):**
  4. **Coastal Support (Chi viện bờ):** Chỉ gọi dạng kỹ năng yểm trợ hỏa lực/trinh sát có **hồi chiêu (cooldown)**, **giới hạn cự ly từ bờ** (chỉ khả dụng ở bản đồ Littoral), **ràng buộc cảm biến (`requires_sensor_track`)**, và có thể bị suy giảm nếu căn cứ bờ bị đánh trúng.
     - *Các gói chi viện chuẩn:* Loạt tên lửa chống hạm bờ (`Coastal ASM Salvo`), Đợt drone cảm tử (`OWA-UAV Swarm`), Tuần tra biển/Radar tầm xa (`MPA / Coastal Recon`), Gây nhiễu điện từ diện rộng (`Coastal EW Jamming`).
- **2 Lớp tác chiến trừu tượng hóa (Tích hợp vào hệ thống, không tạo unit 3D riêng):**
  5. **Electromagnetic / EW:** Bật/tắt radar (`EMCON`), gây nhiễu chủ động/DRFM, mồi bẫy mềm (chaff/flare/active RF decoy), chế áp liên kết UAV/USV.
  6. **Space & C4ISR (Kill Web):** Quét vệ tinh định kỳ (off-map) và chia sẻ khóa mục tiêu `CEC` giữa các đơn vị trong biên đội.

### 3.2. Các nhánh Tech Tree duy trì (Và phần cắt bỏ)

#### A. Nhánh Phương tiện (Platforms)

| Domain | Nhánh duy trì | Vai trò chiến trường hiện đại | Cắt bỏ (Lỗi thời / Thừa scope) |
| :--- | :--- | :--- | :--- |
| **Surface** | USV & Tàu tấn công nhanh tàng hình; Corvette; Frigate (ASW/đa năng); Destroyer (DDG — AESA + 64–128 VLS); LHD/Drone Carrier/CVN | Bầy đàn giá rẻ (USV), ven bờ (Corvette), săn ngầm & hộ tống (Frigate), xương sống phòng không/hỏa lực (DDG), chiếu sức mạnh không quân/drone (LHD/CVN) | Battleship, Tuần dương pháo cổ điển, Tàu quét mìn thuần túy riêng (gộp gỡ mìn vào Corvette/UUV) |
| **Subsurface** | SSK (AIP / Li-ion); SSN (kèm biến thể VLS); UUV / XLUUV | Phục kích vùng nông cực êm (SSK), săn ngầm & tấn công tầm xa (SSN), trinh sát/rải mìn/mồi bẫy (UUV) | SSBN chiến lược (chỉ làm mục tiêu hộ tống nếu cần), tách riêng SSGN (gộp vào nâng cấp VLS của SSN) |
| **Air** | Naval Helicopter (ASW/ASuW); UAV ISR; OWA-UAV / Loitering Munition; MPA & AEW&C; Tiêm kích hạm & EW | Chống ngầm (sonar nhúng + phao thủy âm), mở mắt cho mạng CEC, bào mòn kho đạn VLS, cảnh báo sớm tầm thấp, giành ưu thế trên không & phá lưới AESA | Cường kích thả bom ngu, quá nhiều biến thể tiêm kích trùng vai trò |

#### B. Nhánh Hệ thống & Vũ khí (Systems / Weapons)
1. **Tấn công mặt nước (Strike / ASuW):** Cận âm bám biển → Tàng hình tầm xa / Siêu thanh → Siêu vượt âm / Đạn đạo chống hạm (Hypersonic / ASBM); song song là nhánh bất đối xứng bầy đàn USV + OWA-UAV.
2. **Phòng thủ nhiều lớp (IAMD):** SAM tầm xa & BMD → **SAM Quad-pack** (4 quả / 1 ống VLS) → CIWS / **Laser HEL & Vi sóng HPM** (tầm ngắn, chi phí bắn cực thấp, diệt bầy đàn) → Soft-kill (Chaff/Flare, Active RF Decoy, DRFM EW).
3. **Chống ngầm (ASW):** Sonar thân tàu → Sonar kéo (VDS/TASS) → Phao thủy âm + Trực thăng/UUV → Ngư lôi hạng nặng / Tên lửa mang ngư lôi (ASROC) → Đánh chặn ngư lôi (Hard-kill Anti-Torpedo).
4. **Cảm biến & Mạng lưới (C4ISR):** Radar cơ học → AESA 4 mặt → Dual-band AESA → **CEC / Kill Web** & Vệ tinh SAR/EO.

### 3.3. Danh sách 8 Phe phái Mô phỏng & Động vật Biểu tượng

| # | Biểu tượng (Tên phe) | Khối / Quốc gia tham chiếu | Bản sắc chiến đấu cốt lõi |
| :--- | :--- | :--- | :--- |
| 1 | **Đại Bàng Đầu Trắng** (*Hải quân Đại Bàng*) | Mỹ | Vua mạng lưới CEC & viễn dương toàn diện (CVN, DDG, SSN, máy bay EW/AEW&C). *Nhược:* Đắt, không có SSK AIP. |
| 2 | **Rồng** (*Hải quân Rồng*) | Trung Quốc | Hỏa lực tên lửa tầm xa/siêu vượt âm dày đặc, VLS lớn, A2/AD mạnh, bầy đàn UAV/USV. *Nhược:* Săn ngầm đại dương sâu & không quân hạm ASW còn mới. |
| 3 | **Gấu Trắng** (*Hải quân Gấu Trắng*) | Nga | Sát thủ tàu ngầm (SSN/SSK) & nhét tên lửa quá cỡ/siêu thanh lên tàu nhỏ. *Nhược:* Yếu tàu sân bay, không quân hạm & phòng không hạm đội đồng đều. |
| 4 | **Sư Tử** (*Hải quân Sư Tử*) | Bắc Âu / Biển Bắc *(Anh – Đức – Hà Lan – Thụy Điển – Na Uy)* | Chuyên gia chống ngầm (ASW), tàu tàng hình ven bờ & SSK AIP cực êm. *Nhược:* Mật độ VLS mỗi tàu ít hơn Mỹ/Trung/Hàn. |
| 5 | **Bò Tót / Điểu Sư** (*Hải quân Điểu Sư*) | Tây Âu – Địa Trung Hải *(Pháp – Ý – Tây Ban Nha)* | Tàu tàng hình tinh gọn, phòng không phản ứng nhanh, CIWS pháo dẫn đường & SSN/CATOBAR/LHD. *Nhược:* Thiếu tên lửa tấn công tầm cực xa. |
| 6 | **Hạc Đầu Đỏ** (*Hải quân Hạc Trắng*) | Nhật Bản | Vua ASW & BMD, tàu ngầm pin Li-ion cực êm, khu trục phòng thủ tên lửa, thử nghiệm Railgun. *Nhược:* Không có SSN, thiên về phòng thủ–đánh chặn. |
| 7 | **Hổ** (*Hải quân Hổ*) | Hàn Quốc | "Kho vũ khí nổi" mật độ VLS dày, SSK AIP mang VLS bắn tên lửa hành trình/đạn đạo độc đáo. *Nhược:* Chưa có CVN hoàn chỉnh và SSN. |
| 8 | **Voi** *(hoặc **Rắn Hổ Mang / Công**)* | Ấn Độ | Kho vũ khí lai Đông–Tây, tên lửa hành trình siêu thanh dày đặc, ASROC siêu tầm xa. *Nhược:* Cảm biến/mạng CEC chưa đồng nhất. |

*Mở rộng / Thay thế tùy chọn (ngoài 8 phe chính đợt mô phỏng này):* **Sói Xám** (Thổ Nhĩ Kỳ — chuyên tàu chở drone, USV/UAV tấn công) và **Bọ Cạp** (phe bất đối xứng ven bờ thuần du kích biển & chi viện bờ hồi chiêu nhanh).

> Danh sách ứng viên vũ khí, phương tiện và cảm biến chi tiết cho cả 8 phe được theo dõi tại [CANDIDATE_WEAPONS_8_FACTIONS.md](CANDIDATE_WEAPONS_8_FACTIONS.md), [CANDIDATE_PLATFORMS_8_FACTIONS.md](CANDIDATE_PLATFORMS_8_FACTIONS.md) và [CANDIDATE_SENSORS_8_FACTIONS.md](CANDIDATE_SENSORS_8_FACTIONS.md).

---

## 4. Yêu cầu Kiến trúc Lõi (Core Principles)

1. **Headless CLI First:** Không phụ thuộc Engine đồ họa hay UI loop; chạy tốc độ mục tiêu **500x–5,000x thời gian thực** để thực hiện hàng trăm/nghìn trận Monte Carlo trong vài giây.
2. **Tất định tuyệt đối (Deterministic Simulation):** Sử dụng fixed timestep (`dt = 0.5s`, cấu hình được `0.25–1.0s`), **thứ tự 10 bước mỗi tick cố định** (xem [SIM_MATH_AND_SCHEMA_SPEC.md](SIM_MATH_AND_SCHEMA_SPEC.md)) và `Seeded RNG` riêng cho từng trận. Chạy lại cùng dữ liệu + cùng `seed` phải cho ra kết quả giống hệt 100% để dễ debug bằng Replay Viewer.
3. **100% Data-Driven:** Mọi thông số khí tài, vũ khí, cảm biến, chi viện bờ, học thuyết AI, hằng số mô phỏng (`sim_constants.json`) và `point_cost` đều nạp từ JSON/YAML; hỗ trợ kiểm tra schema (validation) ngay khi khởi chạy.
4. **Hệ Tọa độ & Đơn vị chuẩn SI:** Di chuyển/va chạm dùng **Flat-Earth 2D `(x, y)`** tính bằng mét (`m`) + tầng `z` (`m`); **cong Trái Đất** áp dụng riêng cho `Radar/Optical Horizon`. Đơn vị nội bộ: `m`, `s`, `m/s`, `kg`, `m²`, `dB`, `rad`. *(Formatter chuyển đổi `km`/`nm`/`knots` ở bước báo cáo/viewer.)*

---

## 5. Đặc tả 7 Phân hệ Lõi của Trình Giả lập

### Phân hệ 1: Không gian 2.5D & Môi trường tối giản
- **Tọa độ `(x, y, z)`** với các tầng `z` rời rạc/chuẩn hóa:
  - *Air:* `High` (>8 km), `Medium` (2–8 km), `Low` (100 m–2 km), `Sea-Skimming` (5–30 m).
  - *Surface:* `z = 0`.
  - *Subsurface:* `Periscope` (-15 m), `Above Thermocline` (-50 m), `Below Thermocline` (-150 m), `Deep` (-300 m+).
- **Quy luật vật lý & môi trường bắt buộc:**
  1. **Đường chân trời Radar (Radar Horizon):**
     $$d \approx 4.12 \times (\sqrt{\max(h_1,1)} + \sqrt{\max(h_2,1)}) \text{ (km)}$$
     với `h1, h2` tính theo mét. Buộc hạm đội phải dùng trực thăng/UAV/AEW&C để thấy tên lửa bay bám biển và mục tiêu ngoài đường chân trời.
  2. **Tầng nhiệt & độ sâu đáy biển (`water_depth_m`, `thermocline_depth_m`):** Giảm mạnh tầm phát hiện sonar (`0.30×`) xuyên qua lớp nước phân tầng (chỉ áp khi `water_depth_m > thermocline_depth_m + 30`). Vùng `Littoral` ồn hơn `Open Ocean`, không có tầng sâu `-300 m`.
  3. **Thời tiết & Sóng biển (`sea_state: 0..6`, `weather: Clear / Overcast / Storm`):** Tác động trực tiếp đến nhiễu sóng biển (`sea clutter`), tiếng ồn nền sonar, tốc độ `USV`, tầm `EO/IRST` và suy giảm hiệu suất **`Laser HEL`**.
  4. **Thực thể bản đồ mở rộng:** Đa giác đảo chắn LOS, `CoastalSite` (`CoastalRadarSite`/`CoastalBatterySite` làm mục tiêu cho LACM), và `Minefield` (cho thủy lôi thông minh & UUV/Corvette phá mìn).
  5. **3 Dải cự ly kịch bản chuẩn:** `Littoral Chokepoint` (80–180 km, sâu 75 m, bật Coastal Support), `Regional Sea` (250–450 km, sâu 400 m), và `Blue-Water Stand-off` (600–1,000 km, sâu 2,500 m).

### Phân hệ 2: Bộ Schema Dữ liệu Mô-đun (Modular Data Schemas)
Tách tối thiểu **6 file JSON chuẩn** (chi tiết trường `snake_case` xem [SIM_MATH_AND_SCHEMA_SPEC.md](SIM_MATH_AND_SCHEMA_SPEC.md), dùng mảng `factions[]` cho Shared Pool tránh trùng lặp):

1. **`platforms.json` (Tàu / Ngầm / Máy bay / USV / UAV):**
   - `id`, `factions[]`, `domain`, `role_tags`, **`hull_base_cost`** *(tách khỏi giá đạn & máy bay mang theo: `UnitTotalCost = HullBaseCost + LoadedWeaponCost + EmbarkedAirCost`)*.
   - *Cơ động & Năng lượng:* `max_speed_mps`, `cruise_speed_mps`, `turn_rate_rad_s`, `endurance_s`, `battery_aip_spec` (`nuclear | diesel_electric | aip | li_ion`, `aip_endurance_s`, `snorkel_threshold_pct`).
   - *Chữ ký tàng hình (Signatures):* `rcs_m2`, `ir_signature`, `acoustic_base_db`, `cavitation_speed_kt`, `target_strength_db` (cho Active Sonar).
   - *Sức bền 2 lớp:* `hull_hp` (mốc chìm, tỷ lệ $\text{displacement}^{0.65}$) + `subsystems` (`sensors`, `weapons`, `propulsion`, `flight_deck`) + `damage_control_rate` (chống cháy/ngập).
   - *Trang bị:* `sensor_ids`, **`launch_mounts[]` & `loadout_presets[]`** *(tách riêng từng chuẩn ống VLS không tương thích như `UKSK` vs `Redut`, `Mk 41` vs `Sea Ceptor`)*, `hangar_spec` (`deck_type`: `EMALS/CATOBAR/STOBAR/STOVL/Helipad`, `launch_interval_s`, `rearm_refuel_time_s`, `launch_payload_factor`), `decoys_ew` (có `ammo_count` & `cooldown_s`), `cec_tier`, `can_minesweep`.
2. **`sensors.json`:**
   - `id`, `factions[]`, `type` (`active_radar`, `passive_esm`, `hull_sonar`, `towed_sonar`, `dipping_sonar`, `sonobuoy`, `eo_ir`), `band`, `max_range_m`, `sensitivity`, `stealth_bonus_mult`, `fire_control_channels`, `max_track_level`, `ignores_thermocline`, `towed_speed_cap_mps`, `is_active`.
3. **`weapons.json`:**
   - `id`, `factions[]`, `type`, `target_domains[]`, `seeker_type`, `is_ballistic`, `is_hypersonic`, `min/max_range_m`, **`min/max_altitude_m`**, **`reaction_delay_s`**, **`launch_cadence_s`**, `max_flight_time_s`, `vls_size`, `mount_class`, `warhead_kg`, `impact_mass_kg`, `base_pk`, `evasion_rating`, `ammo_cost`, `dwell_time_s`, `datalink_jam_resistance`, `payload_weapon_id`, **`phases[]`** (`Boost → Cruise → Terminal → PayloadRelease`).
4. **`coastal_support.json`:**
   - `id`, `factions[]`, `type` (`asm_salvo`, `drone_swarm`, `mpa_recon`, `ew_jamming`), `linked_site_type`, `cooldown_s`, `max_charges`, `max_range_from_shore_m`, `requires_sensor_track`, `min_track_level`, `payload_weapon_id`, `salvo_count`, `vulnerable_to_counterstrike`.
5. **`doctrines.json` (Học thuyết phe):**
   - `faction`, `emcon_aggressiveness`, `salvo_size_target`, `use_shoot_shoot_look_below_s`, `risk_tolerance`, `swarm_priority`, `asw_caution`, `ammo_conservation_ratio`, `coastal_trigger_threshold`, `sat_revisit_s`, `sat_mode`.
6. **`scenarios.json`:**
   - `map_band`, `width_m`/`height_m`, `spawn_distance_m`, `water_depth_m`, `thermocline_depth_m`, `ambient_noise_db`, `sea_state`, `weather`, `max_match_duration_s`, `budget_points`, `islands[]`, `coastal_sites[]`, `minefields[]`, `objective_zone`.

### Phân hệ 3: Tách biệt "Sự thật" và "Nhận thức" (Fog of War & Kill Web)
- **Chống AI "maphack":** Tuyệt đối không để AI đọc trực tiếp mảng tọa độ thật (`Ground Truth`).
- Mỗi phe sở hữu một bảng **`FactionTrackTable`** riêng với 4 cấp độ nhận diện:
  1. `Undetected` — Chưa phát hiện.
  2. `Bearing-Only` — Chỉ có góc phương vị (từ ESM hoặc sonar thụ động).
  3. `Coarse Track` — Vùng nghi ngờ có sai số (đủ điều UAV/trực thăng tới trinh sát hoặc thả phao thủy âm).
  4. `Fire-Control Track` — Khóa đủ chính xác để phóng tên lửa/ngư lôi.
- **Mạng CEC / Kill Web:** Nếu cả đơn vị phát hiện (sensor node) lẫn đơn vị bắn (shooter node) đều gắn `has_cec`, Track được chia sẻ tức thì để tàu đang giữ `EMCON` (tắt radar) vẫn khai hỏa hợp lệ.
- Có cơ chế `track_decay` (mất tín hiệu sau một khoảng thời gian nếu cảm biến ngừng quét).

### Phân hệ 4: Chuỗi Giải quyết Chiến đấu & Phòng thủ Nhiều lớp (Combat & IAMD Pipeline)
Mỗi quả tên lửa/ngư lôi/drone cảm tử là một thực thể nhẹ (lightweight struct/object) cập nhật mỗi tick. Khi đạn đi vào vùng phòng thủ của mục tiêu, xử lý tuần tự qua 4 lớp:

1. **Lớp 1 — Phát hiện đạn bay tới:** Phụ thuộc `rcs_m2` của đạn, độ cao bay, đường chân trời radar, `sea_clutter` và `IR` khí động học.
2. **Lớp 2 — Đánh chặn Tầm xa & Tầm trung (VLS SAM / BMD):**
   - Giải **điểm gặp động học (`Lead Intercept`)**, kiểm tra `Engagement Envelope` (tầng độ cao, cờ `is_ballistic`/`is_hypersonic`), `reaction_delay_s`, `launch_cadence_s` và `fire_control_channels`.
   - Hỗ trợ chính sách bắn `Shoot-Look-Shoot` và `Shoot-Shoot-Look`.
   - Tính `Pk` theo tốc độ đạn mục tiêu, độ cơ động (`evasion_rating`), bay bám biển và gây nhiễu.
3. **Lớp 3 — Phòng thủ mềm (`EW × Seeker` Matrix & Decoy hữu hạn):** Phân tách hiệu quả `Chaff/IR`, `Active RF Decoy`, `DRFM Jamming` (vô hiệu trước `IIR`, bị `ARM` khóa ngược *Home-on-Jam*), tắt radar né `ARM` (`INS`), `Acoustic Decoy` (vô hiệu trước ngư lôi siêu khoang `VA-111`), và chế áp liên kết UAV/USV. Tất cả mồi bẫy có `ammo_count` & `cooldown_s`.
4. **Lớp 4 — Đánh chặn Tầm gần (Point Defense):**
   - Pháo/Tên lửa `CIWS` (< 3–5 km), `76/62 Guided-CIWS` (~8 km), `Railgun` (diệt cả đạn siêu vượt âm).
   - `Laser HEL` / `HPM`: tính theo `dwell_time_eff` (chịu suy giảm mạnh khi `Overcast`/`Storm`), không tốn đạn vật lý — khắc chế kinh tế đối với bầy đàn UAV/USV.
5. **Áp dụng sát thương & `Mission Kill`:** Cộng hệ số nổ dưới sống tàu (`2.6×` cho ngư lôi nặng), hệ số động năng ($\frac{1}{2}mv^2$ cho đạn siêu vượt âm/Railgun), hỏng `subsystems` (ARM ưu tiên `sensors`), cháy/ngập nước vs `damage_control_rate`, và đánh dấu **`Mission Kill`** (AI ngừng bắn bồi tránh overkill, tính 70% điểm).

### Phân hệ 5: AI Hành vi 2 Tầng (2-Tier AI Behavior)
Sử dụng kiến trúc **FSM + Utility Scoring / Doctrine Config** (không dùng Machine Learning để giữ tính tất định, nhanh và dễ debug).

- **Tầng 1 — Fleet Commander AI (Cấp biên đội):**
  - Duy trì đội hình chiến thuật (tàu lõi CVN/LHD/DDG ở giữa, Frigate ASW tạo màn chắn vòng ngoài, UAV/trực thăng đẩy lên tuyến đầu).
  - Quản lý `EMCON` toàn biên đội (giữ im lặng radar khi chưa lộ, chỉ bật khi bị tấn công hoặc mất mắt trên không).
  - **Bắn loạt đồng bộ (Coordinated Salvo / Time-on-Target):** Tích đủ số đạn (kết hợp mồi nhử UAV/USV hoặc gọi Coastal Support) rồi mới phóng đồng loạt để bão hòa lưới phòng không đối phương.
  - Quản lý thời điểm kích hoạt gói Coastal Support.
- **Tầng 2 — Unit AI (Cấp đơn vị):**
  - **`TEWA` (Threat Evaluation & Weapon Assignment — bắt buộc phải thông minh):** Đánh giá mối nguy theo tốc độ/loại đạn/khoảng cách để chọn đúng vũ khí đánh chặn (không lãng phí SAM tầm xa đắt tiền bắn drone cảm tử rẻ nếu Quad-pack/CIWS/Laser xử lý được; ưu tiên đánh chặn tên lửa siêu vượt âm/AShM nguy hiểm nhất).
  - *Tàu ngầm:* Giữ tốc độ êm dưới tầng nhiệt; khi phát hiện ngư lôi tiếp cận phải thả mồi bẫy âm thanh, tăng tốc và đổi hướng lẩn tránh.
  - *Trực thăng / MPA / UAV:* Điều tra `Bearing-Only`/`Coarse Track`, thả chuỗi phao thủy âm quanh vùng nghi ngờ; tiêm kích phóng tên lửa ngoài tầm SAM rồi cơ động quay đầu (`crank / turn cold`).

### Phân hệ 6: Trình Phân tích & Hiệu chỉnh Giá điểm Tự động (Balancing & Auto-Pricing Engine)
Chạy đa luồng theo lô (batch Monte Carlo) và **tránh bẫy cân bằng 1v1** (nơi 1 SSK giá rẻ dễ thắng DDG đi lẻ không có lực lượng ASW).

- **3 Bộ kịch bản chuẩn (Test Suites):**
  1. *Role Benchmark:* Kiểm chứng từng nhánh khắc chế hoạt động đúng vai trò (Frigate ASW vs SSK; Laser/Quad-pack vs bầy đàn UAV/USV; DDG vs loạt AShM).
  2. *Mixed-Fleet Equal-Budget:* Ghép các tổ hợp biên đội hỗn hợp ngẫu nhiên hoặc chuẩn hóa có cùng ngân sách điểm (ví dụ `1,000 pts vs 1,000 pts`, `2,500 pts vs 2,500 pts`), chạy `100–300` trận/cặp trên cả `Open Ocean` và `Littoral`.
  3. *Asymmetric Stress Test:* Biên đội nhỏ công nghệ cao vs bầy đàn đông giá rẻ.
- **Các chỉ số xuất báo cáo (`CSV` / `JSON`):**
  - `Win Rate` (theo phe, theo cặp đội hình, theo từng unit xuất hiện).
  - `Value Destroyed / Unit Cost` (tỷ suất hiệu quả chiến đấu).
  - `Ammo Cost Burned / Damage Dealt` (chỉ số đốt đạn VLS).
  - `Marginal Win-Rate Impact` (đo giá trị thật của đơn vị hỗ trợ ít trực tiếp gây sát thương như UAV ISR, AEW&C, EW: *có nó thì tỷ lệ thắng của biên đội tăng thêm bao nhiêu %?*).
  - `Kill Attribution Breakdown` (tỷ lệ tiêu diệt đến từ AShM, Hypersonic, Ngư lôi, USV, OWA-UAV, Coastal ASM...).
  - `Average Time to First Detection` & `Average Match Duration`.
- **Luật thắng/thua & Chống bế tắc (`Anti-Stalemate`):** Giới hạn `max_match_duration_s = 7,200 s`, kết hợp điểm vùng kiểm soát (`Sea Control Zone`) / HVU và điểm `Mission Kill` (70%), trừ nhẹ chi phí đạn đốt lãng phí.
- **Vòng lặp hiệu chỉnh giá tự động (Auto-Pricing Loop):**
  - Dùng **Hồi quy Bradley-Terry phân rã theo đơn vị (Additive Marginal Power Model)** trên dữ liệu đấu **Mirrored Seeds** (đổi 2 bên bản đồ) qua đủ 3 dải cự ly chuẩn.
  - Chỉ cập nhật `hull_base_cost` / `point_cost` với bước học nhỏ ($\eta \in [0.05, 0.15]$, chặn `[0.88, 1.12]`) khi đủ mẫu (`N >= 200`) và khoảng tin cậy **95% Wilson CI** tách rời khỏi 50%.
  - **Cổng Kiểm định AI (`AI Sanity Gate`):** Kiểm tra 4 KPI hành vi (tiêm kích lao vào SAM chưa xả đạn `<5%`, bắn LR-SAM vào drone rẻ `<10%`, SSK chạy >15 kt khi chưa lộ `<5%`, overkill vào `MissionKill` `<5%`) trước khi chấp nhận điều chỉnh giá.

### Phân hệ 7: Trình xem Replay 2D Tối giản (Debug Replay Viewer)
- Khi chạy 1 trận đơn lẻ với 1 `seed` xác định, simulator xuất file `replay.json` ghi snapshot vị trí, track và event log theo từng giây.
- **Giao diện xem:** 1 file **HTML5 Canvas độc lập** (mở thẳng bằng trình duyệt, không cần server/framework nặng):
  - Ký hiệu hình học tối giản: Hình vuông = Surface, Hình tròn = Subsurface, Tam giác = Air, Chấm nhỏ = Munition/Drone.
  - Vòng nét đứt = tầm radar/sonar, đường kẻ = đường khóa/dẫn bắn.
  - Nút chuyển góc nhìn tức thì: **`Ground Truth` | `Phe A (Fog of War)` | `Phe B (Fog of War)`**.
  - Thanh tua thời gian & tốc độ phát (`1x – 100x`).
  - Khung Event Log song song (ví dụ: `04:12 | DDG-1 phát hiện RGM-84 @ 28 km -> phóng 2x RIM-162 -> INTERCEPT`).

---

## 6. Lựa chọn Tech Stack

- **ĐÃ CHỐT:** **C# (.NET 8/9) Class Library thuần** + **Godot** *(máy đã cài sẵn Godot)* + **HTML5 Canvas Viewer** (xem replay 2D độc lập).
  - *Nguyên tắc tách lớp:* Thư viện lõi (`SeaCombat.SimCore`) **không tham chiếu `Godot` namespace**, đảm bảo chạy headless cực nhanh qua CLI cho hàng nghìn trận Monte Carlo và có thể cắm thẳng vào dự án Godot C# khi lên giai đoạn dựng game thật.

*(Môi trường máy đã xác nhận: **`.NET SDK 8.0.428`** đã cài tại `C:\Program Files\dotnet\sdk`. Bản Godot hiện tại tại `C:\Users\tumin\Downloads\Godot_v4.6.3-stable_win64.exe` là bản **Standard (GDScript)** — chưa cần đổi ở giai đoạn Simulator headless; chỉ cần tải bản **Godot 4.6.3 .NET (`mono`)** khi chuyển sang dựng game 3D và cắm thẳng `SeaCombat.SimCore` vào.)*

---

## 7. Lộ trình Triển khai (5 Mốc)

| Mốc | Tên mốc | Sản phẩm bàn giao & Điều kiện hoàn thành (DoD) |
| :--- | :--- | :--- |
| **Mốc 1** | **Khung Lõi & Data Schema** | Tick loop cố định (`dt`), không gian 2.5D, `Seeded RNG`, bộ đọc & validate JSON với 5 đơn vị mẫu (1 DDG, 1 Frigate, 1 SSK, 1 Trực thăng, 1 USV). |
| **Mốc 2** | **Cảm biến, Chiến đấu & Viewer 2D** | Đường chân trời radar, tầng nhiệt sonar, chuỗi đánh chặn 4 lớp (SAM → EW → CIWS/Laser), xuất `replay.json` + trang HTML5 Canvas xem trực quan 1 trận đơn lẻ. |
| **Mốc 3** | **Fog of War, AI 2 Tầng & Coastal Support** | Bảng `FactionTrackTable` độc lập, mạng `CEC`, thuật toán `TEWA`, AI tàu ngầm/trực thăng, bắn loạt đồng bộ (Coordinated Salvo), chi viện bờ có hồi chiêu. |
| **Mốc 4** | **Monte Carlo Runner & Analytics** | Chạy batch đa luồng 3 bộ kịch bản (`Role Benchmark`, `Mixed-Fleet Equal-Budget`, `Asymmetric`), xuất CSV/JSON đầy đủ chỉ số (Win Rate, Cost Exchange, Ammo Burn, Marginal Impact, Kill Attribution). |
| **Mốc 5** | **Nạp Tech Tree & Auto-Pricing** | Nạp đầy đủ dữ liệu **8 nước/khối hải quân** đã chốt (*Đại Bàng, Rồng, Gấu Trắng, Sư Tử, Điểu Sư/Bò Tót, Hạc Đầu Đỏ, Hổ, Voi*) dựa trên [CANDIDATE_WEAPONS_8_FACTIONS.md](CANDIDATE_WEAPONS_8_FACTIONS.md), [CANDIDATE_PLATFORMS_8_FACTIONS.md](CANDIDATE_PLATFORMS_8_FACTIONS.md) và [CANDIDATE_SENSORS_8_FACTIONS.md](CANDIDATE_SENSORS_8_FACTIONS.md) + học thuyết JSON, chạy vòng lặp hiệu chỉnh `point_cost` đến khi hội tụ ổn định. |

---

## 8. Ghi chú Mở (Cần chốt trước khi bắt đầu Mốc 1)

- [x] Chọn ngôn ngữ triển khai lõi Simulator: **C# (.NET) Class Library thuần, tích hợp Godot** *(máy đã cài sẵn Godot)*.
- [x] Chốt số lượng phe phái cho đợt mô phỏng cân bằng: **8 nước/khối hải quân**.
- [x] Hoàn tất audit hệ phương trình toán học & đặc tả JSON Schema chuẩn: [SIM_MATH_AND_SCHEMA_SPEC.md](SIM_MATH_AND_SCHEMA_SPEC.md).
- [x] Cài đặt `.NET 8 SDK` (**`8.0.428`** tại `C:\Program Files\dotnet\sdk`). *(Ghi chú: Godot hiện có là bản Standard/GDScript — bản `Godot .NET (mono)` chỉ cần tải thêm khi bước vào giai đoạn dựng game 3D.)*
- [x] Rà soát & nạp bộ dữ liệu OSINT đợt đầu (4 phe: *Đại Bàng, Rồng, Gấu Trắng, Sư Tử* — 37 vũ khí, 36 cảm biến, 20 phương tiện, 3 kịch bản đối kháng đội hình) vào thư mục `data/`.
- [x] Dựng xong lõi C# `SeaCombat.SimCore`, CLI `SeaCombat.Cli`, bộ unit test `SeaCombat.Tests` và **`SeaCombat.Workbench`** (web UI tương tác chỉnh vũ khí, đội hình/kịch bản, học thuyết AI, hằng số vật lý & chạy replay/batch trực tiếp tại `http://localhost:5050` qua `.\start_workbench.ps1`).
- [x] Áp dụng 3 cải tiến từ lượt chạy OSINT đầu tiên: ưu tiên mục tiêu giá trị cao (không xả AShM hạng nặng vào USV ở xa), `Area Air Defense` cho DDG/IAMD bảo vệ đồng đội, hạ `kinetic_energy_coeff` xuống `8.0e-8`, và bổ sung `RGM-158C` (tàng hình IIR) cho `DDG-51 Flt III`.
- [x] Nâng cấp toàn diện vật lý & tác chiến thực tế (`ISA 1976`, lực cản khí quyển, `multipath`, `look-down clutter`, `CEC horizon gate`, hàng đợi phóng tuần tự, cơ động pha cuối, `plasma attenuation`, phương trình `Pk` 9 nhân tố) + hệ thống **Sự cố ngẫu nhiên (`data/incidents.json`)** tích hợp vào tab mới của `SeaCombat.Workbench` (`11/11` unit test passed).
- [ ] *Tiếp theo:* Dùng Workbench để nạp thêm **4 phe còn lại** (*Điểu Sư, Hạc Đầu Đỏ, Hổ, Voi*), tinh chỉnh kịch bản phục kích tàu ngầm, rồi mới chốt ngân sách `point_cost`.
