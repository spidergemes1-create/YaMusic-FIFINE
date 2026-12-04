from pathlib import Path
import json, zipfile
base=Path(__file__).resolve().parent
output=base/'dist'
output.mkdir(exist_ok=True)
uid='com.spidergames.yandexmusic'
name=uid+'.sdPlugin'
def action(key,title,tip):
 return dict(UUID=uid+'.'+key, Name=title, Tooltip=tip, Icon='images/'+key+'.png', States=[dict(Image='images/'+key+'.png')], Controllers=['Keypad'], SupportedInMultiActions=False, UserTitleEnabled=False, PropertyInspectorPath="inspector.html")
actions=[action('previous','Предыдущий трек','Вернуться к предыдущему треку'),action('toggle','Играть / пауза','Поставить на паузу или продолжить'),action('next','Следующий трек','Переключить трек'),action('cover','Обложка трека','Обложка меняется по ходу воспроизведения. Нажатие ставит трек на паузу или продолжает его.')]
actions += [
 action('like','Лайк','Поставить лайк текущему треку'),
 action('dislike','Дизлайк','Поставить дизлайк текущему треку'),
 action('louder','Громче','Увеличить громкость Яндекс Музыки на 5 процентных пунктов'),
 action('quieter','Тише','Уменьшить громкость Яндекс Музыки на 5 процентных пунктов'),
]
manifest=dict(Actions=actions, SDKVersion=3, Author='Spider Games', Name='Я.Музыка', Description='Управление настольной Яндекс Музыкой из FIFINE Control Deck', Category='Я.Музыка', Icon='images/cover.png',CategoryIcon='images/cover.png',Version='0.5.1',CodePath='Deck-0.5.1.exe',OS=[dict(Platform='windows',MinimumVersion='10')],Software=dict(MinimumVersion='3.10'))
with zipfile.ZipFile(output/name,'w',zipfile.ZIP_DEFLATED) as z:
 z.writestr(name+'/manifest.json',json.dumps(manifest,ensure_ascii=False,indent=2))
 z.write(base/'Deck.exe',name+'/'+manifest['CodePath'])
 for inspector in ['inspector.html','inspector.js']:
  z.write(base/inspector,name+'/'+inspector)
 for item in actions:
  icon=item['Icon']
  z.write(base/'assets'/Path(icon).name,name+'/'+icon)
with zipfile.ZipFile(output/name) as z:
 assert z.testzip() is None
 assert all(part.split('/')[0]==name for part in z.namelist())
