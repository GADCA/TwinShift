import unittest
from unittest.mock import patch
from profiles import windows,details

class UsageTest(unittest.TestCase):
    def setUp(self):
        self.window=dict(windowDurationMins=300,usedPercent=88,resetsAt=2100000000)
        self.result=dict(rateLimits=dict(primary=self.window))
    def test_remaining(self):
        self.assertEqual(windows(self.result),[dict(minutes=300,left=12,reset=2100000000,slot=0)])
    def test_zero_is_valid(self):
        self.window['usedPercent']=100
        self.assertEqual(windows(self.result)[0]['left'],0)
    def test_prefer_codex(self):
        self.result['rateLimitsByLimitId']=dict(codex=dict(secondary=dict(self.window,windowDurationMins=10080)))
        self.assertEqual(windows(self.result)[0]['minutes'],10080)
        self.assertEqual(windows(self.result)[0]['slot'],1)
    def test_expired(self):
        with patch('profiles.time.time',return_value=2100000000):
            self.assertFalse(windows(self.result))
    def test_invalid(self):
        for val in (-1,101,True,None,'0'):
            self.window['usedPercent']=val
            self.assertFalse(windows(self.result))
    def test_wrong_pool(self):
        self.result['rateLimits']['limitId']='other'
        self.assertFalse(windows(self.result))
    def test_plan_and_zero_balance(self):
        self.result['rateLimits']['credits']=dict(balance='0',hasCredits=False)
        self.assertEqual(details({'planType':'plus'},self.result),dict(plan='Plus',credits='0'))
    def test_no_guessed_balance(self):
        self.assertEqual(details({},None),dict(plan='',credits=''))
        self.assertEqual(details({},dict(rateLimits=dict(credits=dict(balance='x'))))['credits'],'')
    def test_credit_pool(self):
        self.result['rateLimitsByLimitId']=dict(codex=dict(credits=dict(balance='12.5')))
        self.assertEqual(details({},self.result)['credits'],'12.5')
        self.result['rateLimitsByLimitId']['codex']['credits']['unlimited']=True
        self.assertEqual(details({},self.result)['credits'],'∞')
