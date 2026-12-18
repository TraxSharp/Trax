Feature: Staff decide the returns the check could not
  A return the shop's check could not decide waits for a person. Staff see every customer's
  returns, and accept or refuse the ones left unchecked. An accepted return is refunded as one
  the check accepts. A customer still sees only their own.

  Background:
    Given Ada is a customer
    And Bo is a staff member
    And Ada has a return

  Scenario: Staff see a customer's return the check could not decide
    Given Ada's return could not be checked
    Then Bo's returns show status "Not checked yet"

  Scenario: Staff accept a return the check could not decide
    Given Ada's return could not be checked
    When Bo accepts Ada's return
    Then Ada's return is being refunded
    And Ada's returns show status "Being refunded"

  Scenario: Staff refuse a return the check could not decide
    Given Ada's return could not be checked
    When Bo refuses Ada's return
    Then Ada's return was declined
    And Ada's returns show status "Refused"

  # The refund is scheduled by a run on the worker, which the tests do not start.
  @in-memory
  Scenario: A return staff accept is accepted once its refund is scheduled
    Given Ada's return could not be checked
    When Bo accepts Ada's return
    Then Ada's return is being refunded
    When the refund is scheduled
    Then Ada's return is accepted
    And Ada's returns show status "Accepted"

  @in-memory
  Scenario: A refund that cannot be scheduled leaves the return for staff
    Given Ada's return could not be checked
    When Bo accepts Ada's return
    Then Ada's return is being refunded
    When the refund cannot be scheduled
    Then Ada's return could not be checked

  @in-memory
  Scenario: A refund called off leaves the return for staff
    Given Ada's return could not be checked
    When Bo accepts Ada's return
    Then Ada's return is being refunded
    When the refund is called off
    Then Ada's return could not be checked
