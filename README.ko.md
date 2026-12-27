# Earth 3D 원본

[English](README.md) · **한국어**

[Earth 탐색 화면](https://kds5601.github.io/earth/)에는 미리보기만 표시합니다. 이 저장소는 [모델 목록](catalog.json)을 관리하고, 용량이 큰 GLB는 [버전별 릴리스](https://github.com/KDS5601/earth-assets/releases/tag/v1)에 분리해 보관합니다.

| 모델 | 범위 | 기준점 |
|---|---|---|
| [지구 전체](https://github.com/KDS5601/earth-assets/releases/download/v1/earth-wgs84.glb) | 정점 582,122개 | 지구 중심 |
| [서울 주변](https://github.com/KDS5601/earth-assets/releases/download/v1/seoul-terrain.glb) | 100 × 100 km | 북위 37.5665°, 동경 126.9780° |
| [한라산 주변](https://github.com/KDS5601/earth-assets/releases/download/v1/halla-terrain.glb) | 50 × 50 km | 북위 33.3617°, 동경 126.5292° |

## GPT와 다른 제작 프로그램에서 사용하는 방법

[JSON 목록](https://raw.githubusercontent.com/KDS5601/earth-assets/main/catalog.json)에서 필요한 모델의 종류, 위치, 범위와 버전을 확인합니다. `license`로 이용 조건을 확인하고 `url`에서 해당 GLB만 받아 `bytes`와 `sha256`을 대조합니다. `file`은 로컬 원본 저장소 안의 상대 경로입니다. 사용하는 프로그램에서 외부 파일을 읽을 수 있어야 합니다.

한 단위는 1m입니다. 지구 전체는 지구 중심 기준이고, 지역 모델은 중심점을 수평 원점으로 한 정거리 방위도법을 사용합니다. GLB의 X축은 동쪽, Y축은 높이, Z축은 남쪽입니다. 해저까지 포함하며 높이를 과장하지 않았습니다. 현재 건물과 도로 원본은 없습니다.

## 자료 출처

NOAA NCEI의 [ETOPO 2022](https://doi.org/10.25921/fd45-gt74) [60초 간격 고도·수심 자료](https://oceanwatch.pifsc.noaa.gov/erddap/griddap/ETOPO_2022_v1_60s.html)를 2026년 12월 27일에 조회해 가공했습니다. EGM2008 표고의 0m를 WGS84 타원체 표면에 맞춘 근사 지형입니다. 측량이나 법적 판단에 사용할 수 없습니다. 재사용 시 NOAA 출처를 표시해 주세요. 원천 자료에는 해당 자료의 이용 조건이, 자체 코드와 문서에는 [프로젝트 라이선스](https://github.com/KDS5601/earth/blob/main/LICENSE)가 적용됩니다.
