"""How well ParlaMint utterances resolve to persons and to a faction on the sitting date.

Usage: python -I -X utf8 research/spikes/parlamint_linking.py data/parlamint
"""
import sys, glob, re
from collections import Counter, defaultdict
from datetime import date
from lxml import etree
T='{http://www.tei-c.org/ns/1.0}'; X='{http://www.w3.org/XML/1998/namespace}id'
root=sys.argv[1]
lp=etree.parse(root+'/ParlaMint-UA-listPerson.xml').getroot()
orgrole={o.get(X):o.get('role') for o in etree.parse(root+'/ParlaMint-UA-listOrg.xml').getroot().iter(T+'org')}
persons={}; img=Counter()
for p in lp.iter(T+'person'):
    affs=[]
    for a in p.findall(T+'affiliation'):
        ref=(a.get('ref') or '').lstrip('#')
        f=a.get('from'); t=a.get('to')
        affs.append((ref,a.get('role'),f[:10] if f else None,t[:10] if t else None))
    g=[x.get('url') for x in p.iter(T+'graphic')]
    persons[p.get(X)]=(affs,g)
    for u in g:
        m=re.search(r'dep_img(\d+)/([a-z]+)\d',u or '');
        if m: img[(m.group(1),m.group(2))]+=1
def at(affs,d,pred):
    return [a for a in affs if pred(a) and a[2] and a[2]<=d and (a[3] is None or a[3]>=d)]
utt=Counter(); fr_state=Counter(); unknown=Counter()
for f in sorted(glob.glob(root+'/20*/*.xml')):
    d=re.search(r'(\d{4}-\d{2}-\d{2})',f).group(1)
    for u in etree.parse(f).getroot().iter(T+'u'):
        who=(u.get('who') or '').lstrip('#'); ana=u.get('ana')
        if who not in persons: unknown[who]+=1; utt['not_in_listPerson']+=1; continue
        utt['linked']+=1
        if ana!='#regular': continue
        affs=persons[who][0]
        mp=at(affs,d,lambda a:a[0]=='ВРУ' and a[1]=='member')
        fr=at(affs,d,lambda a:orgrole.get(a[0])=='parliamentaryGroup' and a[1]=='member')
        gov=at(affs,d,lambda a:a[1] in ('minister','deputyMinister','head','deputyHead'))
        key=('MP' if mp else 'notMP')+'/'+('fr0' if not fr else 'fr1' if len(fr)==1 else 'frMany')+('/gov' if gov else '')
        fr_state[key]+=1
print('utterances',utt)
print('regular-speaker state at date', fr_state.most_common())
print('top unknown who', unknown.most_common(5))
print('image id patterns (convocation,prefix)', sorted(img.items())[:30])
