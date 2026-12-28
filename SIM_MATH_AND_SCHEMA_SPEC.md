# Đặc tả Hệ Phương trình Toán học & JSON Schema Chuẩn (`SeaCombat.SimCore`)

> **Phiên bản:** v1.0 (Chốt sau vòng Audit Tiền-Mốc 1 — Sẵn sàng cài đặt C# `.NET` Class Library)  
> **Dự án:** `SeaCombat`  
> **Liên kết tài liệu:** [SIMULATOR_REQUIREMENTS.md](SIMULATOR_REQUIREMENTS.md) · [CANDIDATE_WEAPONS_8_FACTIONS.md](CANDIDATE_WEAPONS_8_FACTIONS.md) · [CANDIDATE_PLATFORMS_8_FACTIONS.md](CANDIDATE_PLATFORMS_8_FACTIONS.md) · [CANDIDATE_SENSORS_8_FACTIONS.md](CANDIDATE_SENSORS_8_FACTIONS.md)

---

## 1. Quy ước Chung, Hệ Tọa độ & Vòng lặp Tick Tất định

### 1.1. Hệ Tọa độ & Đơn vị Chuẩn (SI)
- **Mặt phẳng chiến thuật:** Hệ tọa độ phẳng **Flat-Earth 2D `(x, y)`** tính bằng mét (`m`), kết hợp độ cao/độ sâu `z` (`m`, dương = trên mặt biển, âm = dưới mặt biển, `0` = mặt nước).
- **Cong Trái Đất:** Chỉ áp dụng riêng cho hàm `RadarHorizon` / `OpticalHorizon`. Trong phạm vi bản đồ ≤ 1,000 km, sai số khoảng cách phẳng < 0.3%, tối ưu tốc độ mô phỏng Monte Carlo.
- **Đơn vị nội bộ:** `m`, `s`, `m/s`, `kg`, `m²`, `dB`, `rad` (hướng `0 rad` = trục `+X` / Đông, tăng ngược chiều kim đồng hồ).
- **Quy đổi chỉ ở lớp Báo cáo/Viewer:** `1 nm = 1,852 m`, `1 knot = 0.514444 m/s`, `Mach 1 ≈ 340.3 m/s` (mặt biển) hoặc `295.1 m/s` (tầng cao > 11 km).
- **Fixed Timestep:** Mặc định `dt = 0.5 s` (cấu hình được `0.25–1.0 s`). Mỗi trận sở hữu 1 instance `SeededRng` độc lập (ví dụ `Xoshiro256**` hoặc `SplitMix64`), tuyệt đối không dùng `Random.Shared` hay đồng hồ hệ thống.

### 1.2. Thứ tự Thực thi 10 Bước trong Mỗi Tick (Deterministic Tick Pipeline)

Mọi trận đấu chạy đúng thứ tự dưới đây để tránh phụ thuộc vào thứ tự duyệt danh sách:

1. **Environment & Weather:** Cập nhật chu kỳ vệ tinh (`Sat-ISR`), thời tiết/sóng biển (nếu `enable_weather`), và thời gian sống còn lại của phao thủy âm (`sonobuoy_lifetime_s`).
2. **Kinematics, Resources & Deck Timers:** Cập nhật vị trí/vận tốc/xoay hướng, trừ nhiên liệu máy bay (`fuel_endurance_s`), pin/AIP tàu ngầm (`battery_pct`, `aip_endurance_s`), `cooldown` vũ khí/mồi bẫy/chi viện bờ, và hàng đợi cất–hạ cánh tàu sân bay (`launch_interval_s`, `recovery_interval_s`, `rearm_refuel_time_s`).
3. **Sensor Scan & Track Fusion:** Quét Radar/ESM/IRST/Sonar/Sat-ISR → giao hội ESM (≥2 nút) → chia sẻ qua mạng `CEC/Datalink` → áp dụng `track_decay` lên `FactionTrackTable` riêng từng phe.
4. **Fleet Commander AI & Coastal Support Eval:** Đánh giá đội hình, trạng thái `EMCON` biên đội, lịch bắn loạt đồng bộ (`Coordinated Salvo / Time-on-Target`), và kích hoạt gói `Coastal Support` (nếu đủ điều kiện).
5. **Unit AI & `TEWA`:** Phân loại mối nguy, chọn vũ khí đánh chặn theo ngưỡng kinh tế & envelope, quyết định né đạn/thả mồi bẫy/lặn sâu/snorkel/RTB/tiếp dầu.
6. **Launch Queue Execution:** Tiêu thụ đạn từ `launch_mounts[]`, tạo thực thể đạn/UAV/USV/ngư lôi/phao thủy âm mới, ghi nhận `fire_control_channels` đang chiếm dụng.
7. **Munition Kinematics, Phase Transitions & Intercept Solver:** Cập nhật chuyển pha (`Boost → Cruise → Terminal → PayloadRelease`), tính va chạm/điểm gặp động học (`Lead Intercept`), tự hủy khi hết nhiên liệu/quá `max_flight_time_s`.
8. **4-Layer IAMD & Minefield Resolution:** Chạy tuần tự Lớp 1 (Phát hiện) → Lớp 2 (VLS SAM) → Lớp 3 (Soft-Kill `EW × Seeker`) → Lớp 4 (CIWS / Guided 76mm / Railgun / Laser HEL / HPM) → kiểm tra kích hoạt `Minefield`.
9. **Damage, Flooding/Fire, Damage Control & Mission Kill:** Áp dụng sát thương lớp vỏ/dưới sống tàu/động năng, phân bổ hỏng `subsystems`, chạy `damage_control_rate`, đánh dấu `MissionKill` hoặc `Sunk`, xử lý máy bay mồ côi khi tàu mẹ chìm.
10. **Objective Scoring, Victory Check & Replay Snapshot:** Cộng điểm vùng kiểm soát/HVU, kiểm tra điều kiện thắng hoặc hết `max_match_duration_s`, ghi snapshot mỗi `snapshot_interval_s` (mặc định `1.0 s`) khi bật chế độ replay.

---

## 2. Hệ Phương trình Cảm biến, Thủy âm, Pin/AIP & C4ISR

### 2.1. Radar & Đường Chân trời
$$R_{\text{horizon}} = 4120 \times \left(\sqrt{\max(h_s, 1)} + \sqrt{\max(h_t, 1)}\right) \quad \text{(m)}$$
với $h_s = \max(z_s, 1)$ và $h_t = \max(z_t, 1)$ là độ cao anten cảm biến và mục tiêu (`m`). Kiểm tra thêm tia `LOS(x_s, y_s, h_s -> x_t, y_t, h_t)` có bị đa giác đảo che khuất hay không.

$$R_{\text{radar}} = \min\!\left(R_{\text{horizon}},\; R_{\text{ref}} \times \left(\frac{\text{RCS}_{\text{target}}}{\text{RCS}_{\text{ref}}}\right)^{0.25} \times F_{\text{band}} \times F_{\text{clutter}} \times F_{\text{jam}}\right)$$

- **`RCS_ref`:** Chuẩn hóa theo `1.0 m²` (hoặc cấu hình riêng từng radar).
- **`F_band` (Lợi thế chống tàng hình băng sóng dài):**
  - `S` / `C` / `X`-band: `1.0`.
  - `L`-band: `1.15` nếu `RCS_target < 0.5 m²` (else `1.0`).
  - `UHF` / `VHF`: `1.35–1.50` nếu `RCS_target < 0.5 m²` (else `1.0`), nhưng **giới hạn cấp track tối đa = `Coarse Track`** (cần radar S/X-band hoặc đầu dò ARH/IIR khóa bồi để nâng lên `Fire-Control Track`).
- **`F_clutter` (Nhiễu sóng biển đối với mục tiêu bay bám biển `z_t <= 50 m` hoặc tàu nhỏ):**
  $$F_{\text{clutter}} = \max\!\left(0.65,\; 1.0 - 0.05 \times \text{sea\_state}\right)$$
  (với `sea_state ∈ {0..6}`; mục tiêu ở `z_t > 100 m` nhận `1.0`).
- **`F_jam` (Gây nhiễu EW chủ động / Burn-through):**
  $$F_{\text{jam}} = \frac{1}{\left(1 + \sum_j J_j(d_j)\right)^{0.25}}$$
  trong đó $J_j(d_j) = \text{jam\_power}_j \cdot (R_{\text{jam\_ref}} / \max(d_j, 5000))^2$ chỉ tính khi nguồn nhiễu $j$ nằm trong hình nón góc nhiễu (`main-lobe` / `stand-off` ≤ 250 km) và cùng băng tần. Chặn dưới `F_jam >= 0.30` để luôn tồn tại cự ly burn-through.
- **Phát hiện từng tick:** Khi $d \le R_{\text{radar}}$, xác suất phát hiện tích lũy theo chu kỳ quét: $P_d = 1 - \exp(-\lambda_{\text{scan}} \cdot (R_{\text{radar}} / \max(d, 1))^2 \cdot dt)$, giới hạn cập nhật nhanh hơn cho mục tiêu đang trong vùng `Fire-Control`.

### 2.2. Passive ESM / ELINT & Giao hội (Triangulation)
- Chỉ bắt được đơn vị đang **phát xạ chủ động** (`has_active_radar_on = true` hoặc đầu dò `ARH` đang bật pha cuối).
- **Tầm phát hiện:** $R_{\text{esm}} = \min\!\left(1.25 \cdot R_{\text{horizon}},\; k_{\text{esm}} \cdot R_{\text{emitter\_ref}}\right)$ với $k_{\text{esm}} \in [1.5, 2.0]$ tùy `sensitivity`.
- **Cấp Track:** Mặc định `Bearing-Only` (góc phương vị kèm sai số $\sigma_\theta \in [1^\circ, 3^\circ]$).
- **Giao hội nâng cấp:** Nếu **≥2 nút ESM** cùng phe có liên kết mạng (`Tier 1/2`) bắt cùng 1 phát xạ với góc cắt $\Delta\theta \in [10^\circ, 170^\circ]$ → tự động nâng lên `Coarse Track`.

### 2.3. EO / IRST (Miễn nhiễm Gây nhiễu RF)
- `is_active = false`, không bị ảnh hưởng bởi `F_jam`.
- **Độ nóng khí động học cho tên lửa bay nhanh:**
  $$I_{\text{eff}} = \text{ir\_signature} \times \left(1 + 0.6 \times \max(0,\; M - 1)^2\right)$$
  (tên lửa siêu thanh/siêu vượt âm $M \ge 3$ rất sáng trên IRST bất kể RCS thấp).
- **Tầm phát hiện:**
  $$R_{\text{ir}} = \min\!\left(R_{\text{horizon}},\; R_{\text{ir\_ref}} \times I_{\text{eff}}^{0.5} \times W_{\text{opt}}\right)$$
  với hệ số thời tiết $W_{\text{opt}}$: `Clear = 1.0`, `Overcast = 0.65`, `Storm = 0.30`.

### 2.4. Thủy âm (Passive Sonar vs Active Sonar)
Sử dụng mô hình **Phương trình Sonar Rút gọn** (đơn vị `dB`, dễ hiệu chỉnh trực quan):

- **Độ ồn nguồn phát (`SL_target`, `dB`):**
  $$\text{SL}(v, z) = \text{SL}_{\text{base}} + k_v \cdot \max(0,\; v_{\text{kt}} - v_{\text{quiet}})^2 + \Delta_{\text{cav}}(v_{\text{kt}}, z) + \Delta_{\text{snorkel}}$$
  - Ngưỡng tạo bọt chân vịt tăng theo độ sâu: $v_{\text{cav}}(z) = v_{\text{cav},0} + 0.03 \cdot |z|$ (`knots`, chỉ áp cho tàu ngầm). Vượt ngưỡng → cộng nhảy bậc **$\Delta_{\text{cav}} = +20\text{ dB}$**.
  - Đang bật ống thở (`snorkel_state = true` ở `-15 m`) → cộng **$\Delta_{\text{snorkel}} = +25\text{ dB}$** và nâng `RCS` nổi lên `1.5–3.0 m²`.
- **Nhiễu nền (`NL`, `dB`) & Tự ồn (`SelfNoise`, `dB`):**
  - `NL_map`: `Open Ocean = 62 dB`, `Regional = 68 dB`, `Littoral = 76 dB`, cộng thêm `+1.5 * sea_state`.
  - `SelfNoise(v_listener)`: tăng phi tuyến khi tàu/ngầm nghe chạy nhanh (`> 12 kt`), làm mù dần sonar thụ động của chính mình.
- **Vùng mù đuôi (`Baffles`):** Nếu tàu ngầm không kéo `TASS` và góc mục tiêu nằm trong cung `±25°` phía sau đuôi (`|rel_bearing| > 155°`) → phạt `-18 dB` (gần như mù).
- **Suy giảm tầng nhiệt (`Thermocline`):** Chỉ áp dụng khi `water_depth_m > thermocline_depth_m + 30`. Nếu nguồn phát và đầu thu nằm khác phía độ sâu `thermocline_depth_m` (mặc định `-100 m`) **và** đầu thu không phải `VDS/TASS`, `Dipping Sonar`, hay `Sonobuoy` đặt sâu → nhân **`0.30×`** vào tầm phát hiện.
- **Giới hạn kéo `VDS/TASS`:** Khi tàu mặt nước triển khai sonar kéo (`towed_deployed = true`), tốc độ tối đa bị khóa ở `v_max_towed` (**`9.5–10.3 m/s` ≈ `18.5–20 kt`**). Cần `60 s` để thu/thả mảng.
- **Tách riêng 2 chế độ:**
  1. **Passive Sonar:** $R_{\text{passive}} = R_{\text{p\_ref}} \cdot 10^{(\text{SL}_{\text{target}} - \text{NL} - \text{SelfNoise} + \text{Sens}_{\text{bonus}})/20} \cdot F_{\text{thermo}} \cdot F_{\text{baffle}}$ (trả về `Bearing-Only`; giao hội ≥2 nút hoặc `VDS/Dipping` đủ gần nâng lên `Coarse`/`Fire-Control Track`).
  2. **Active Sonar (`ping`):** Không phụ thuộc độ êm mục tiêu, chỉ phụ thuộc **Target Strength (`TS_target`)** (tàu ngầm vỏ phủ cao su/hình kim cương như `Type 212CD` được trừ `TS`!):
     $$R_{\text{active}} = R_{\text{a\_ref}} \cdot 10^{(\text{TS}_{\text{target}} - \text{TS}_{\text{ref}})/20} \cdot F_{\text{thermo}}$$
     Trả về trực tiếp `Fire-Control Track`, nhưng **bị mọi sonar thụ động của tàu ngầm nghe ngược ở tầm `2.2 × R_active`** (cấp `Bearing-Only`).

### 2.5. Pin, AIP & Snorkel của Tàu ngầm
Công suất tiêu thụ điện theo định luật lực cản bậc 3:
$$P(v) = P_{\text{hotel}} + c_p \cdot v^3$$
- **`SSN` (Hạt nhân):** `battery_pct = 100%` vĩnh viễn, không cần snorkel.
- **`SSK` thường (`Project 636.3`):** Chạy pin hoàn toàn; khi `battery_pct <= 15%`, AI buộc phải chuyển sang `Snorkel` tại `z = -15 m` (nạp đầy ~1.5–2 giờ ngoài đời; trong sim nén tỷ lệ hoặc giới hạn để đảm bảo xảy ra trong trận 2 giờ nếu SSK chạy tốc độ cao).
- **`SSK AIP` (`Type 212CD`, `A26`, `Type 039C`, `KSS-III B2`, `S-80 Plus`, `P75I`):** Hệ thống AIP tự gánh toàn bộ `P(v)` khi `v <= v_aip_max` (`~2.5–3.5 m/s` ≈ `5–7 kt`) trong suốt `aip_endurance_s`. Nếu tăng tốc vượt `v_aip_max`, phần công suất dư rút thẳng từ pin chính!
- **`SSK Li-ion` (`SS-513`, `KSS-III B2`):** Dung lượng pin lớn hơn (`2.5–3.0×` ắc quy chì-axit) và sạc lại nhanh hơn khi snorkel, cho phép bứt tốc né ngư lôi lâu hơn mà không phải nổi ngay.

### 2.6. C4ISR / CEC & Vệ tinh Trinh sát (`Sat-ISR`)
| Cấp mạng | Quyền chia sẻ Track | Hỗ trợ bắn hợp đồng | Độ trễ chia sẻ |
| :--- | :--- | :--- | :---: |
| **`Tier 1` (Full CEC)** | Chia sẻ cả **`Fire-Control Track`** | Bắn SAM/AShM qua mắt UAV/`E-2D` khi tàu tắt radar (`EMCON`) | `0.5 s` |
| **`Tier 2` (Fleet Datalink)** | Chia sẻ `Coarse Track` (+ `Bearing-Only` giao hội) | Bắn tầm xa cần mid-course update hoặc đầu dò tự dẫn pha cuối (`ARH/IIR`) | `2.0–4.0 s` |
| **`Tier 3` (Local / Hybrid)** | Chia sẻ `Coarse Track` trong phạm vi hẹp | Khó đồng bộ `Time-on-Target` liên tàu; bắn tầm xa chủ yếu tự khóa | `6.0–12.0 s` |

- **Vệ tinh (`Sat-ISR`):** Quét bản đồ mỗi `sat_revisit_s` (ví dụ `180 s` Mỹ/Trung gần bờ, `240–300 s` EU/Nhật/Hàn, `360–420 s` Nga/Ấn Độ).
  - Loại **`SAR`:** xuyên mây nhưng chủ yếu bắt mục tiêu mặt nước lớn (`RCS >= Medium`, tức `Corvette` trở lên).
  - Loại **`EO`:** độ phân giải cao (thấy cả `USV`), nhưng bị nhân xác suất theo `weather` (`Clear = 1.0`, `Overcast = 0.25`, `Storm = 0.0`).
  - Luôn trả về `Coarse Track` có `track_ttl_s = 90–120 s` (không thấy tàu ngầm lặn sâu).

---

## 3. Động học Chiến đấu, Giao tranh Đa pha, IAMD 4 Lớp & Sát thương

### 3.1. Điểm Gặp Động học (`Lead Intercept`) & Cửa sổ Phản ứng
Trước khi tàu phòng thủ phóng đạn đánh chặn (hoặc tàu tấn công phóng ngư lôi/AShM), giải phương trình bậc hai:
$$(v_t^2 - v_m^2) t^2 + 2(\vec{r} \cdot \vec{v}_t) t + r^2 = 0$$
với $\vec{r} = \vec{p}_t - \vec{p}_s$, $\vec{v}_t$ là vận tốc mục tiêu (lấy từ `FactionTrackTable`, không đọc Ground Truth!), $v_m$ là vận tốc trung bình của đạn. Chọn nghiệm dương nhỏ nhất $t_{\text{int}}$.

**Điều kiện hợp lệ (`Engagement Envelope`):**
1. Khoảng cách điểm gặp $d_{\text{int}} = v_m \cdot t_{\text{int}}$ nằm trong `[min_range_m, max_range_m]`.
2. Độ cao/độ sâu mục tiêu nằm trong `[min_altitude_m, max_altitude_m]`.
3. `target.domain ∈ weapon.target_domains[]`.
4. Nếu mục tiêu mang cờ `is_ballistic` → đòi hỏi `can_intercept_ballistic == true`; nếu `is_hypersonic` ($M \ge 5$) → đòi hỏi `can_intercept_hypersonic == true`.
5. Tàu phòng thủ còn trống ít nhất 1 `fire_control_channel` (nếu đạn cần dẫn bắn) và đã qua `reaction_delay_s` kể từ lúc phát hiện mối nguy + `launch_cadence_s` kể từ phát bắn trước trên cùng bệ phóng.

> **Hệ quả thực tế:** Tên lửa bám biển Mach 3 (`1,020 m/s`) lộ diện ở `33 km` chỉ cho cửa sổ `~32 s`. Trừ `reaction_delay_s = 4–6 s`, tàu phòng thủ rất khó kịp thực hiện 2 chu kỳ `Shoot-Look-Shoot`, làm nổi bật rõ giá trị của `EMCON`/`AEW&C`, `Shoot-Shoot-Look`, và `Quad-pack`.

### 3.2. Máy Trạng thái Đa pha của Đạn (`Multi-Phase Munition`)
Mỗi đạn đi qua các pha theo cấu hình `phases[]` trong `weapons.json`:
1. **`Boost`:** Rời ống phóng (`z` tăng hoặc lao ra khỏi mặt nước), tốc độ khởi điểm.
2. **`Cruise`:** Bay/bơi ở độ cao/độ sâu hành trình `cruise_alt_m`, tốc độ `cruise_speed_mps`.
3. **`Terminal`:** Kích hoạt khi khoảng cách tới mục tiêu $\le$ `terminal_sprint_range_m` (ví dụ `YJ-18` & `3M54` tăng tốc từ `Mach 0.8` lên `Mach 2.9–3.0` ở `40 km` cuối; `YJ-21` & `CPS-HGB` bổ nhào góc cao; `AShM` bật đầu dò `ARH` tự khóa).
4. **`PayloadRelease`:** Dành cho `RUM-139C`, `Yu-8`, `91RT2`, `Type 07`, `K745A1`, `ASROC-IT`, và **`ASROC-LR-IN` (600 km)** — khi tới gần tọa độ `Coarse/FC Track`, tự hủy thân tên lửa và sinh ra thực thể ngư lôi (`payload_weapon_id`) tại mặt nước!

### 3.3. Chuỗi Phòng thủ 4 Lớp (IAMD Pipeline)
- **Lớp 1 — Phát hiện đạn:** Sử dụng phương trình Radar / IRST (mục 2.1, 2.3) lên chính thực thể đạn bay tới.
- **Lớp 2 — VLS SAM & BMD:**
  $$P_{k,\text{sam}} = \text{clamp}\!\left(\text{base\_pk} \times F_{\text{speed}} \times F_{\text{evasion}} \times F_{\text{sea\_skim}} \times F_{\text{aspect}} \times F_{\text{jam\_sam}},\; 0.05,\; 0.96\right)$$
  - `F_speed`: giảm dần khi tốc độ mục tiêu vượt ngưỡng thiết kế (đặc biệt $M \ge 3$ và $M \ge 5$).
  - `F_evasion = 1 - 0.08 * target.evasion_rating` (với `evasion_rating ∈ [0..5]`).
  - `F_sea_skim = 0.85` nếu mục tiêu bay `< 30 m` (trừ đạn chuyên chống bám biển).
  - Chính sách bắn (cấu hình bởi `TEWA` / `doctrines.json`): `Shoot-Look-Shoot` (tiết kiệm đạn khi cửa sổ thời gian dài) vs `Shoot-Shoot-Look` (bắt buộc khi gặp đạn siêu thanh/siêu vượt âm hoặc thời gian chạm < `2 × t_int + 6 s`).
- **Lớp 3 — Soft-Kill (`EW × Seeker` Matrix):**
  Bảng hệ số **còn hiệu lực (`multiplier` nhân vào `base_pk` đầu dò địch)** khi tàu/ngầm tung biện pháp đối kháng:

| Đầu dò địch \ Đối kháng | `Chaff / IR` | `Active RF Decoy` | `DRFM Jamming` | `Tắt Radar (EMCON)` | `Acoustic Decoy` |
| :--- | :---: | :---: | :---: | :---: | :---: |
| **`ARH` (Radar chủ động)** | `0.80` | **`0.55`** | **`0.60`** | `1.00` | `1.00` |
| **`IIR` (Hồng ngoại ảnh)** | `0.82` | **`1.00`** | **`1.00`** | `1.00` | `1.00` |
| **`Dual (ARH + IIR)`** | `0.85` | `0.82` | `0.85` | `1.00` | `1.00` |
| **`ARM` (Chống bức xạ)** | `1.00` | `0.90` | **`1.15` *(HoJ)*** | **`0.35` *(INS)*** | `1.00` |
| **`Acoustic` (Ngư lôi)** | `1.00` | `1.00` | `1.00` | `1.00` | **`0.45–0.55`** |
| **`Supercavitating` (`VA-111`)** | `1.00` | `1.00` | `1.00` | `1.00` | **`1.00`** |

  - **Kho mồi bẫy hữu hạn:** Mọi `Chaff/IR`, `Active RF Decoy`, và `Acoustic Decoy` đều có `ammo_count` và `cooldown_s` (không được spam vô hạn).
  - **Chế áp liên kết Drone/USV:** Các đạn/unit điều khiển từ xa (`OWA-UAV`, `USV` rẻ) có `datalink_jam_resistance ∈ [0..1]`; nếu rơi vào vùng `EW` địch vượt ngưỡng, tốc độ/chính xác giảm mạnh hoặc mất điều khiển (`aborted`).
- **Lớp 4 — Point Defense (`CIWS` / `Guided 76mm` / `Railgun` / `Laser HEL` / `HPM`):**
  - **Pháo CIWS / Guided 76mm / Railgun:** Xác suất diệt theo loạt ngắn (dựa trên `burst_pk`, tầm bắn và thời gian lưu đạn trong vùng diệt). Riêng `76/62 Guided-CIWS` có tầm `8 km`, `Railgun` có sơ tốc `Mach 6–7` đủ bắn mục tiêu siêu vượt âm.
  - **Laser `HEL` / Vi sóng `HPM`:** Không tốn đạn vật lý, tích lũy năng lượng theo thời gian chiếu **`dwell_time_eff`**:
    $$t_{\text{dwell,eff}} = \frac{t_{\text{dwell,base}} \times \left(d / d_{\text{ref}}\right)^2}{W_{\text{laser}}}$$
    với $W_{\text{laser}}$ theo thời tiết: **`Clear = 1.0`**, **`Overcast = 0.55`**, **`Storm = 0.15`**. Riêng `HPM` đánh diện rộng (`AoE` hình nón) hiệu quả cao với bầy đàn `OWA-UAV` giá rẻ không bọc chống EMP.

### 3.4. Sát thương 2 Lớp, Cháy/Ngập nước & `Mission Kill`
- **Tổng sát thương hiệu dụng:**
  $$D_{\text{eff}} = k_{\text{type}} \times \text{warhead\_kg}^{0.75} + k_{\text{ke}} \times \left(\frac{1}{2} m_{\text{impact}} v_{\text{impact}}^2\right)$$
  - `k_type`: Trúng thượng tầng (`AShM/LACM/Drone`) = `1.0`; Ngư lôi nhẹ (`324/400mm`) = `1.5`; Thủy lôi = `1.8`; Ngư lôi nặng nổ dưới sống tàu (`533mm under-keel`) = **`2.6`**.
  - `k_ke`: Hiệu chuẩn sao cho động năng của đạn `Mach 7` (`3M22`, `YJ-21`, `Railgun`) cộng thêm ~`30–80%` sát thương xuyên phá kết cấu.
- **Định cỡ HP thân tàu tham chiếu (để cân bằng giữa tàu nhỏ và tàu lớn):**
  $$\text{hull\_hp} \approx c_h \times \text{displacement\_tons}^{0.65}$$
- **Phân bổ sát thương Subsystem (`sensors` / `weapons` / `propulsion` / `flight_deck`):**
  - Mặc định theo loại đạn (`ARM` đánh **75%** vào `sensors`, `25%` vào `hull`; ngư lôi đánh nặng vào `propulsion` và `hull`; bom/AShM đánh đều).
  - Suy giảm năng lực tuyến tính theo tỷ lệ `HP`: ví dụ `sensors < 50%` → giảm `40%` tầm radar & `fire_control_channels`; `propulsion < 30%` → tốc độ tối đa giảm còn `35%`.
- **Cháy lan / Ngập nước & Chữa cháy (`Damage Control`):** Mỗi phát trúng nặng thêm `ongoing_dps` vào tàu, giảm dần mỗi tick bởi `damage_control_rate` của tàu (tàu lớn có hệ thống chữa cháy tốt hơn hẳn tàu `800 t`).
- **Trạng thái `Mission Kill`:** Gắn cờ khi `sensors_hp == 0` **HOẶC** (`weapons_hp == 0` và không còn máy bay hoạt động) **HOẶC** `(hull_hp / max_hull_hp < 0.25 && ongoing_dps > damage_control_rate)`.
  - AI ngừng khóa thêm vũ khí lên mục tiêu `Mission Kill` (trừ khi không còn mục tiêu khác) → **chặn lỗi overkill làm méo chỉ số `Ammo Cost Burned`**.
  - Tính **70% giá trị điểm** cho phe bắn hỏng (100% nếu tàu chìm hẳn).

---

## 4. Chu trình Hàng không (Sortie Cycle), Căn cứ Bờ & Thủy lôi

### 4.1. Vận hành Boong bay (`hangar_spec`)
- **Phân loại boong (`deck_type`):**
  - `EMALS` / `CATOBAR`: Phóng được máy bay nặng (`E-2D`, `KJ-600`, `EA-18G`), `launch_payload_factor = 1.0`, `launch_interval_s = 25–45 s`.
  - `STOBAR` (`IAC-1`): `launch_payload_factor = 0.78` (giảm tầm/tải vũ khí tiêm kích), không phóng được AEW&C cánh bằng cỡ lớn, `launch_interval_s = 45–60 s`.
  - `STOVL` (`LHA-8`, `CVF-08`, `LHD-Trieste`, `DDH-183 Mod`): Chỉ phóng trực thăng, drone nhỏ và `F-35B` (`launch_payload_factor = 0.85`).
  - `Helipad` (DDG/Frigate/Corvette): `max_deck_spots = 1–2`, chỉ trực thăng/VTOL UAV.
- **Chu kỳ xuất kích:** `InHangar` → `Launching` (`launch_interval_s`, giới hạn `max_deck_spots`) → `Airborne` → `Recovering` (`recovery_interval_s`) → `RearmRefuel` (`rearm_refuel_time_s`, trừ kho đạn/nhiên liệu chung của tàu mẹ).
- **Nhiên liệu, Tiếp dầu & Phao thủy âm:**
  - Khi `fuel_remaining_s <= t_return_to_host * 1.15`, AI buộc phải `RTB`.
  - Nếu biên đội có UAV tiếp dầu (`MQ-25`), máy bay được nạp thêm nhiên liệu trên không để kéo dài tầm chiến đấu.
  - Trực thăng/UAV/MPA mang `sonobuoy_capacity` hữu hạn; mỗi phao hoạt động trong `sonobuoy_lifetime_s` (ví dụ `1,800–3,600 s`).
- **Tàu mẹ mất năng lực (`flight_deck_hp == 0` hoặc `Sunk`):** Máy bay đang bay trở thành `orphaned` — có thể hạ cánh nhờ tàu mẹ đồng minh còn boong tương thích trong tầm nhiên liệu, nếu không sẽ tự hủy khi cạn xăng.

### 4.2. Thực thể Căn cứ Bờ (`CoastalSite` — Bản đồ `Littoral`)
Để tên lửa hành trình tấn công bờ (`LACM`: `RGM-109E`, `CJ-10`, `3M14`, `MdCN-N`, `K-SLCM-3`, `K-SLBM-4`) có giá trị định giá thực tế:
- Bản đồ `Littoral` sinh các thực thể tĩnh có tọa độ `(x, y)` trên bờ: `CoastalRadarSite` (cấp cảm biến bờ) và `CoastalBatterySite` (cung cấp gói `Coastal Support`).
- Có `hull_hp`, `rcs_m2`, và phòng không tự vệ ngắn (tùy chọn).
- Nếu `CoastalBatterySite` mất `> 50%` HP → `cooldown` gói chi viện bờ tương ứng tăng `2×`; nếu bị phá hủy → khóa vĩnh viễn gói chi viện đó trong trận.

### 4.3. Bãi Thủy lôi (`Minefield`)
- Thực thể vùng tròn `(x, y, radius_m, density, owner_faction)` do tàu ngầm (`Mk 67`, `EM-52/56`, `Smart Littoral Mine`) hoặc `XLUUV` rải.
- **Xác suất kích nổ mỗi tick** khi tàu địch đi qua bán kính: $P_{\text{mine}} = 1 - \exp(-k_m \cdot \text{density} \cdot (v / v_{\text{ref}})^2 \cdot dt)$ (chạy chậm giảm rủi ro; nổ dưới sống tàu với `k_type = 1.8`).
- Tàu/UUV gắn cờ `can_minesweep` (như `OZZ-5`, `USV-North`, `Corvette`) giảm dần `density` theo `minesweep_rate_per_s` khi đi vào mép bãi.

---

## 5. Khung Kịch bản, Luật Thắng/Thua & Toán học Auto-Pricing

### 5.1. Ba Dải Cự ly Chuẩn (`Scenario Bands`)
Mọi kết quả cân bằng `point_cost` chuẩn phải lấy trọng số qua cả 3 môi trường để không thiên vị 1 phe:

| Dải kịch bản | Cự ly khởi điểm | Độ sâu đáy (`water_depth_m`) | Tầng nhiệt | `Coastal Support` & Đảo | Ngôi sao chiến thuật |
| :--- | :---: | :---: | :---: | :---: | :--- |
| **`Littoral Chokepoint`** | `80–180 km` | `75 m` | Yếu / tắt | **Bật** (+ `CoastalSite` + Đảo) | `SSK AIP`, `USV`, `Corvette`, `LACM`, `Minefield`, `Guided CIWS` |
| **`Regional Sea`** | `250–450 km` | `400 m` | Mạnh (`-100 m`) | Tắt hoặc xa bờ | `Frigate ASW`, `DDG`, `AShM Mach 3`, `Heli/UAV` |
| **`Blue-Water Stand-off`** | `600–1,000 km` | `2,500 m` | Mạnh (`-100 m`) | Tắt | `CVN`, `SSN`, `AEW&C`, `EW Jet`, `Hypersonic / ASBM` |

### 5.2. Luật Chống Bế tắc & Điểm Thắng (`Anti-Stalemate & Objective`)
- `max_match_duration_s = 7,200 s` (2 giờ mô phỏng).
- Có **Vùng Kiểm soát (`Sea Control Zone`)** ở giữa bản đồ và/hoặc **Mục tiêu HVU**.
- **Tổng điểm chiến thuật (`BattleScore`):**
  $$\text{Score}_A = \text{ValueDestroyed}_B + 0.70 \times \text{ValueMissionKilled}_B + \text{ObjectiveBonus}_A - 0.10 \times \text{AmmoCostBurned}_A$$
- Thắng sớm nếu tiêu diệt/Mission-Kill toàn bộ tàu chiến chủ lực địch. Khi hết giờ, phe có `Score` cao hơn ít nhất `10%` thắng; ngược lại tính `Draw`.

### 5.3. Tách Giá & Hồi quy Bradley-Terry Phân rã Đơn vị (`Auto-Pricing`)
- **Tách giá thân tàu và trang bị:**
  $$\text{UnitTotalCost} = \text{HullBaseCost} + \sum (\text{LoadedWeaponCost}) + \sum (\text{EmbarkedAirCost})$$
- **Hồi quy sức mạnh biên (Additive Marginal Power Model):**
  Từ kết quả đấu hỗn hợp dùng **Mirrored Seeds** (chạy 2 lần mỗi seed: đổi bên `A ↔ B` để triệt tiêu lợi thế địa hình), giải tối ưu `logistic regression` có điều chuẩn L2:
  $$\text{logit}\!\left(P(A \text{ thắng } B)\right) = \sum_{i} w_i \cdot (n_{A,i} - n_{B,i}) + \beta_{\text{side}} + \beta_{\text{map}}$$
  với $w_i$ là đóng góp sức mạnh biên của nền tảng/gói trang bị $i$, $n_{A,i}$ là số lượng trong biên đội $A$.
- **Điều chỉnh `point_cost` an toàn:**
  Tính hiệu suất sức mạnh trên giá $\rho_i = w_i / \text{cost}_i$ và so với trung vị toàn cục $\bar{\rho}$. Chỉ cập nhật khi số trận có mặt **$N_i \ge 200$** và khoảng tin cậy **95% Wilson CI** tách rời khỏi mốc `0.50`:
  $$\text{cost}_i^{(t+1)} = \text{cost}_i^{(t)} \times \text{clamp}\!\left(\left(\frac{\rho_i}{\bar{\rho}}\right)^{\eta},\; 0.88,\; 1.12\right), \quad \eta \in [0.05, 0.15]$$

### 5.4. Cổng Kiểm định AI (`AI Sanity Gate`)
Trước khi chấp nhận bất kỳ đợt Auto-Pricing nào, hệ thống kiểm tra 4 KPI hành vi:
1. Tỷ lệ tiêm kích bay thẳng vào vùng `SAM` khi chưa xả hết đạn tầm xa: **phải `< 5%`**.
2. Tỷ lệ bắn `SAM` tầm xa đắt tiền vào drone giá rẻ khi `Quad-pack`/`CIWS`/`Laser` còn rảnh: **phải `< 10%`**.
3. Tỷ lệ `SSK` chạy `> 15 kt` khi chưa bị phát hiện/truy đuổi: **phải `< 5%`**.
4. Tỷ lệ bắn bồi vào mục tiêu đã gắn cờ `MissionKill` (overkill): **phải `< 5%`**.

Nếu vi phạm KPI → gắn cờ **lỗi AI**, dừng cập nhật giá cho đến khi sửa thuật toán AI.

---

## 6. Đặc tả Chuẩn 6 File JSON Schema (`snake_case` cho C# `System.Text.Json`)

Toàn bộ ID dùng chung `factions[]` để không nhân đôi bản ghi.

### 6.1. `weapons.json`
```json
{
  "id": "YJ-18",
  "factions": ["dragon"],
  "type": "ashm",
  "target_domains": ["surface"],
  "seeker_type": "arh",
  "is_ballistic": false,
  "is_hypersonic": false,
  "min_range_m": 15000,
  "max_range_m": 450000,
  "min_altitude_m": -5,
  "max_altitude_m": 100,
  "reaction_delay_s": 3.0,
  "launch_cadence_s": 2.0,
  "max_flight_time_s": 1800,
  "vls_size": 1.0,
  "mount_class": "cn_850mm_vls",
  "warhead_kg": 300,
  "impact_mass_kg": 1200,
  "base_pk": 0.85,
  "evasion_rating": 3,
  "ammo_cost": 18,
  "dwell_time_s": 0,
  "burst_pk": 0,
  "datalink_jam_resistance": 0.85,
  "payload_weapon_id": null,
  "phases": [
    { "name": "cruise", "speed_mps": 272, "altitude_m": 15, "trigger_range_m": 450000 },
    { "name": "terminal", "speed_mps": 1020, "altitude_m": 10, "trigger_range_m": 40000 }
  ]
}
```

### 6.2. `sensors.json`
```json
{
  "id": "AN-SPY-6-V1",
  "factions": ["eagle"],
  "type": "active_radar",
  "band": "dual_sx",
  "is_active": true,
  "max_range_m": 450000,
  "ref_rcs_m2": 1.0,
  "ref_ts_db": 10.0,
  "sensitivity": 1.25,
  "scan_rate_hz": 0.5,
  "stealth_bonus_mult": 1.0,
  "fire_control_channels": 24,
  "max_track_level": "fire_control",
  "ignores_thermocline": false,
  "towed_speed_cap_mps": null,
  "deploy_time_s": 0
}
```

### 6.3. `platforms.json`
Thay `vls_cells` đơn lẻ bằng **`launch_mounts[]`** + **`loadout_presets[]`** và tách **`hull_base_cost`**.
```json
{
  "id": "Type-055",
  "factions": ["dragon"],
  "domain": "surface",
  "role_tags": ["ddg", "iamd", "strike", "flagship"],
  "hull_base_cost": 320,
  "displacement_tons": 13000,
  "max_speed_mps": 15.4,
  "cruise_speed_mps": 10.3,
  "turn_rate_rad_s": 0.035,
  "endurance_s": 86400,
  "rcs_m2": 450,
  "ir_signature": 1.2,
  "acoustic_base_db": 138,
  "cavitation_speed_kt": 16,
  "target_strength_db": 22,
  "hull_hp": 1100,
  "subsystems": { "sensors": 300, "weapons": 320, "propulsion": 280, "flight_deck": 120 },
  "damage_control_rate": 4.5,
  "cec_tier": 1,
  "sensor_ids": ["Type-346B-AESA", "ESM-726-CN", "IRST-CN", "SJD-9-HMS", "SJG-311-VDS"],
  "launch_mounts": [
    {
      "mount_id": "vls_main",
      "mount_class": "cn_850mm_vls",
      "cells": 112,
      "allowed_weapon_ids": ["HHQ-9B", "HQ-26", "YJ-18", "YJ-21", "FM-3000N", "Yu-8"]
    },
    {
      "mount_id": "pd_sam",
      "mount_class": "short_sam_rail",
      "cells": 24,
      "allowed_weapon_ids": ["HHQ-10"]
    },
    {
      "mount_id": "ciws_1",
      "mount_class": "ciws_gun",
      "cells": 1,
      "allowed_weapon_ids": ["H-PJ-11"]
    },
    {
      "mount_id": "gun_1",
      "mount_class": "main_gun",
      "cells": 1,
      "allowed_weapon_ids": ["H-PJ-45"]
    }
  ],
  "decoys_ew": {
    "chaff_ir_ammo": 40,
    "active_rf_decoy_ammo": 8,
    "acoustic_decoy_ammo": 6,
    "ew_jam_power": 1.0,
    "cooldown_s": 12
  },
  "battery_aip_spec": null,
  "hangar_spec": {
    "deck_type": "helipad",
    "max_deck_spots": 2,
    "launch_interval_s": 45,
    "recovery_interval_s": 60,
    "rearm_refuel_time_s": 300,
    "launch_payload_factor": 1.0,
    "default_embarked_ids": ["Z-20F", "Z-20F"]
  },
  "can_minesweep": false,
  "loadout_presets": {
    "balanced": {
      "vls_main": { "HHQ-9B": 48, "FM-3000N": 12, "YJ-18": 24, "YJ-21": 16, "Yu-8": 12 },
      "pd_sam": { "HHQ-10": 24 }
    }
  }
}
```

*(Ghi chú: Đối với tàu ngầm, `battery_aip_spec` chứa `type`: `"nuclear" | "diesel_electric" | "aip" | "li_ion"`, `battery_capacity_kwh`, `aip_endurance_s`, `aip_max_speed_mps`, `snorkel_charge_rate_kw`, `snorkel_threshold_pct`.)*

### 6.4. `coastal_support.json`
```json
{
  "id": "DF-21D-Coastal",
  "factions": ["dragon"],
  "type": "asm_salvo",
  "linked_site_type": "coastal_battery",
  "cooldown_s": 240,
  "max_charges": 3,
  "max_range_from_shore_m": 1000000,
  "requires_sensor_track": true,
  "min_track_level": "coarse",
  "payload_weapon_id": "YJ-21",
  "salvo_count": 4,
  "vulnerable_to_counterstrike": true
}
```

### 6.5. `doctrines.json`
```json
{
  "faction": "dragon",
  "emcon_aggressiveness": 0.65,
  "salvo_size_target": 12,
  "use_shoot_shoot_look_below_s": 40,
  "risk_tolerance": 0.70,
  "swarm_priority": 0.80,
  "asw_caution": 0.55,
  "ammo_conservation_ratio": 0.20,
  "coastal_trigger_threshold": 0.60,
  "sat_revisit_s": 210,
  "sat_mode": "sar_eo"
}
```

### 6.6. `scenarios.json`
```json
{
  "id": "regional_sea_2500",
  "map_band": "regional_sea",
  "width_m": 500000,
  "height_m": 300000,
  "spawn_distance_m": 360000,
  "water_depth_m": 400,
  "thermocline_depth_m": -100,
  "ambient_noise_db": 68,
  "sea_state": 3,
  "weather": "clear",
  "max_match_duration_s": 7200,
  "budget_points": 2500,
  "coastal_support_enabled": false,
  "islands": [],
  "coastal_sites": [],
  "minefields": [],
  "objective_zone": { "x": 250000, "y": 150000, "radius_m": 25000, "points_per_s": 0.5 }
}
```

---

## 7. Chuẩn hóa Dữ liệu, Vá Lệch Tham chiếu & Feature Flags (Vòng 1 vs Vòng 2)

### 7.1. Danh sách Shared Pool (`factions[]` dùng chung 1 ID duy nhất)
- **Vũ khí:** `RGM-184A`, `RIM-161`, `RIM-174`, `RIM-66M`, `RIM-162-Blk2`, `RIM-116-Blk2`, `Mk-15`, `Mk-45`, `127-64-LW`, `76-62-SR`, `Mk-54-Mod1`, `BVRAAM-Ramjet`, `AIM-120D`, `AGM-184J`, `AK-630M`, `FC-ASW-Sub`, `FC-ASW-Sup`, `Light-AShM-Heli`, `324mm-LWT-EU`, `DM2A4`.
- **Phương tiện:** `F-35B`, `E-2D`, `NH90-NFH`, `AW159`, `MH-60R`.
- **Cảm biến:** `AN-APG-81`, `AN-APY-9`, `AN-SPY-1D-V`, `AN-AQS-22`, `E-801-AEW-Heli`, `Fighter-AESA-FR`.

### 7.2. Tách các Mã Gộp (Mandatory Compound ID Splits)
Không dùng 1 dòng chung cho các biến thể lệch tầm/tốc độ/khả năng:
- `PJ-10` (290 km) **vs** `PJ-10-ER` (800 km)
- `FC-ASW-Sub` (cận âm tàng hình) **vs** `FC-ASW-Sup` (siêu thanh Mach 3+)
- `AIM-120D` **vs** `AIM-260`
- `YJ-12` (Mach 3) **vs** `YJ-21K` (siêu vượt âm phóng từ máy bay)
- `48N6DM` (250 km) **vs** `40N6M` (380 km)
- `CJ-10` (cận âm) **vs** `CJ-100` (siêu thanh)
- `Type-093B` **vs** `Type-095`
- `Project-20380` **vs** `Project-20385`
- `Project-22350` **vs** `Project-22350M`

### 7.3. Sửa Lệch Tham chiếu Giữa 3 File Ứng viên
| Vị trí | Lỗi hiện tại | Cách chuẩn hóa |
| :--- | :--- | :--- |
| `Type 022` (Phe 2 — Platforms) | Ghi tương thích `AK-630` (không có trong bảng Phe 2 Weapons) | Đổi sang mã Trung Quốc `H-PJ-13` (30mm 6 nòng) trong `weapons.json` |
| `F-110` (Phe 5 — Platforms) | Tham chiếu `RIM-162 Block 2` & `324mm LWT` | Thêm `"griffin"` vào mảng `factions[]` của `RIM-162-Blk2` & `324mm-LWT-EU` |
| `S-80 Plus` (Phe 5 — Platforms) | Tham chiếu `DM2A4` | Thêm `"griffin"` vào mảng `factions[]` của `DM2A4` |
| Đơn vị nhỏ/UAV/UUV (cả 8 phe) | Chưa có mã cảm biến riêng cho `LCS-2`, `Type 022`, `Project 22800`, `PKX-B`, `NGMV`, `USV-*`, `UUV-*`, `GJ-11N`, `WZ-7`, `VSR700`, `MQ-25` | Bổ sung **4 hồ sơ cảm biến nhẹ dùng chung:** `Light-Surface-Radar` (tầm ~60–100 km), `USV-EO-Nav` (~15–25 km), `UAV-SAR-EO` (quét biển/EO), `UUV-SideScan-Sonar` (~5–10 km) |

### 7.4. Feature Flags (Mở dần độ phức tạp mà KHÔNG phải sửa Schema JSON)
| Flag (`SimConfig`) | Vòng 1 (Core Loop) | Vòng 2 (Full Fidelity) | Tác dụng |
| :--- | :---: | :---: | :--- |
| `enable_fog_of_war` | `true` | `true` | Luôn bật để chống AI maphack |
| `enable_thermocline_and_battery` | `true` | `true` | Bảo vệ sự khác biệt giữa SSK / AIP / Li-ion / SSN |
| `enable_kinematic_intercept` | `true` | `true` | Đúng bản chất tốc độ Mach 3/5 vs cận âm |
| `enable_coastal_sites` | `false` *(tạm)* | `true` | Bật cùng bản đồ `Littoral` + LACM |
| `enable_weather` | `false` *(Clear cố định)* | `true` | Kiểm định suy giảm `Laser HEL` / `EO` / `sea_state` |
| `enable_minefields` | `false` | `true` | Kiểm định `Mk 67`, `EM-52/56`, `OZZ-5`, `USV-North` |
| `enable_carriers` | `false` | `true` | Bật `CVN` / `LHD` / `Sortie Cycle` / `MQ-25` |
| `enable_hypersonics` | `false` | `true` | Đo độ nhảy vọt giá điểm của `CPS-HGB`, `YJ-21`, `3M22`, `Railgun` |

*(Ghi chú: Toàn bộ hằng số hiệu chuẩn như `c_h`, `k_type`, `k_ke`, `F_sea_skim`, `eta` được lưu tập trung trong `sim_constants.json` để có thể tinh chỉnh mà không cần biên dịch lại `SeaCombat.SimCore`.)*

---

## 8. Nâng cấp Vật lý Thực tế & Hệ thống Sự cố Ngẫu nhiên (`v1.1` — Đã cài đặt trong `SeaCombat.SimCore`)

Sau vòng rà soát độ chuẩn xác vật lý & tác chiến, `SeaCombat.SimCore` đã được bổ sung các cơ chế sau:

1. **Khí quyển ISA 1976 (`Atmosphere.cs`):** Tốc độ âm thanh giảm từ `340.3 m/s` (mặt biển) → `295.1 m/s` (`≥ 11 km`) để tính **Mach thực**; mật độ khí quyển $\rho(z)/\rho_0$ dùng cho **lực cản khí động**.
2. **Lực cản khí động, gia tốc mượt & `kinematic_stall`:**
   - Sau thời gian đốt `boost_time_s`, SAM và đạn siêu vượt âm giảm tốc theo $a_{\text{drag}} = k_d \cdot (\rho(z)/\rho_0) \cdot v^2$ (chuẩn đạn đạo thực $k_d \approx 1.8\times 10^{-5}\text{ m}^{-1}$ cho LR-SAM, `2.8e-5` cho Quad-pack, `1.0e-5` cho siêu vượt âm).
   - SAM rơi xuống dưới `sam_stall_speed_mps` (`350 m/s`) tự hủy (`kinematic_stall`).
   - Giới hạn tốc độ rẽ theo G-load: $\omega_{\max} = (G_{\max} \cdot g) / v$; hỗ trợ cơ động pha cuối (`sea_skim_weave`, `popup_dive`, `high_g_jink`, `ballistic_dive`) và trôi đầu dò `plasma_attenuation` cho đạn Mach 6+.
3. **Radar thực tế hơn:** Hiệu chuẩn `ref_rcs_m2 = 80 m²` cho radar DDG chính, thêm suy giảm **`sea_skim_multipath_mult` (`0.68×` ở `≤ 20 m`)**, nhiễu **`look_down_non_aew_clutter_mult` (`0.52×`)**, xác suất phát hiện theo chu kỳ quét và **cổng chân trời `CEC`** (chỉ `Tier 1 CEC` + `DatalinkCec SAM` mới bắn chặn được mục tiêu chưa lọt vào radar mặt nước).
4. **Phương trình `Pk` 9 nhân tố (SAM):**
   $$P_k = \text{clamp}\!\left((P_{k,\text{base}} + \sigma_{\text{battle}}) \cdot F_{\text{speed}} \cdot F_{\text{range}} \cdot F_{\text{evasion/weave}} \cdot F_{\text{sea-skim}} \cdot F_{\text{stealth}} \cdot F_{\text{aspect}} \cdot F_{\text{saturation}} \cdot F_{\text{jam}},\; 0.03,\; 0.95\right)$$
5. **Hàng đợi phóng tuần tự (`PendingLaunches`):** Loạt tấn công và cặp `Shoot-Shoot-Look` phóng cách nhau đúng `launch_cadence_s`, chịu ảnh hưởng của kẹt bệ `vls_jam`.
6. **Hệ thống Sự cố Ngẫu nhiên (`data/incidents.json` — `IncidentSystem.cs`):** Bật/tắt độc lập trong `SeaCombat.Workbench` hoặc `--no-incidents` ở CLI:
   - *Con người & Cơ khí:* `crew_reaction_jitter`, `weapon_misfire` / `sam_misfire` (theo `reliability`), `warhead_dud`, `vls_jam`, `radar_glitch`, `laser_overheat`.
   - *Chuỗi hư hại:* `propulsion_casualty`, `secondary_explosion`, `cic_critical_hit`.
   - *Môi trường & Mạng:* `evaporation_duct` (tăng chân trời radar `1.35×`), `squall_front` (+2 Sea State, xấu thời tiết), `biologics_false_contact` (sonar giả), `cec_blackout` (tụt bậc CEC tạm thời).
