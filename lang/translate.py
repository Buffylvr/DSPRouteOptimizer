# Route Optimizer: writes lang/<code>.txt. Run: py lang/translate.py <extract file>
import sys, os
here = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, here)
sys.path.insert(0, os.path.join(here, '..', '..', 'tools'))
from lang_write import write
import tr_eu, tr_asia_ru

HEADER = {
    'fr': "# Route Optimizer - français. Traduit par un modèle de langage IA, au mieux. Corrections bienvenues.",
    'de': "# Route Optimizer - Deutsch. Von einem KI-Sprachmodell übersetzt, nach bestem Bemühen. Korrekturen willkommen.",
    'es': "# Route Optimizer - español. Traducido por un modelo de lenguaje de IA, lo mejor posible. Se agradecen correcciones.",
    'ja': "# Route Optimizer - 日本語。AI 言語モデルによる翻訳（ベストエフォート）。修正歓迎。",
    'ko': "# Route Optimizer - 한국어. AI 언어 모델 번역(최선을 다한 번역). 수정 환영.",
    'ru': "# Route Optimizer - русский. Переведено языковой моделью ИИ, насколько возможно. Исправления приветствуются.",
}
for mod in (tr_eu, tr_asia_ru):
    for code, trs in mod.T.items():
        write(sys.argv[1], os.path.join(here, code + '.txt'), trs, HEADER[code])
