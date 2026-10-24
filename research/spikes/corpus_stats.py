"""Corpus-wide counts for the local ParlaMint-UA copy: utterances, segments, languages, tallies, bill mentions.

Usage: python -I -X utf8 research/spikes/corpus_stats.py data/parlamint
"""
import re, sys, glob
from collections import Counter
from lxml import etree
T='{http://www.tei-c.org/ns/1.0}'
X='{http://www.w3.org/XML/1998/namespace}id'
L='{http://www.w3.org/XML/1998/namespace}lang'
root=sys.argv[1]
files=sorted(glob.glob(root+'/20*/*.xml'))
ana=Counter(); lang=Counter(); segs=0; utts=0; words=0
bill_ann=0; bill_nums=Counter(); files_with_ann=0; time_notes=0; vote_tally=0
speakers=set(); first=None; last=None
ann_re=re.compile(r'(?:реєстраційн\w*\s+номер\w*|реєстр\.?\s*№|№)\s*(\d{3,5}(?:-[\dа-яієґ]+)?)', re.I)
tally_re=re.compile(r'^\s*За\s*[-–—]\s*\d+')
sample=[]
for f in files:
    t=etree.parse(f).getroot()
    d=re.search(r'(\d{4}-\d{2}-\d{2})',f).group(1)
    first=first or d; last=d
    had=False
    for u in t.iter(T+'u'):
        utts+=1; ana[u.get('ana')]+=1; speakers.add(u.get('who'))
        for s in u.iter(T+'seg'):
            segs+=1; lang[s.get(L)]+=1
            txt=''.join(s.itertext()); words+=len(txt.split())
            if tally_re.match(txt): vote_tally+=1
            if 'chair' in (u.get('ana') or ''):
                for m in ann_re.finditer(txt):
                    bill_ann+=1; had=True; bill_nums[m.group(1)]+=1
                    if len(sample)<8 and 'розгляд' in txt: sample.append((s.get(X), txt[:220]))
    time_notes+=sum(1 for _ in t.iter(T+'time'))
    files_with_ann+=had
print('files',len(files),first,last)
print('utterances',utts,'segments',segs,'words',words,'distinct speakers',len(speakers))
print('u@ana',ana.most_common())
print('seg@lang',lang.most_common())
print('chair bill-number mentions',bill_ann,'files with any',files_with_ann,'distinct numbers',len(bill_nums))
print('top numbers',bill_nums.most_common(12))
print('5599 mentions', {k:v for k,v in bill_nums.items() if k.startswith('5599')})
print('time elements',time_notes,'vote tally segs',vote_tally)
for s in sample: print(' SAMPLE',s)
